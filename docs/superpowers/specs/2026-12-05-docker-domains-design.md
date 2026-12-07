# Domains and certificates for Docker applications

Status: designed 2026-12-05, not built. Roadmap: "Domains and certificates (decided 2026-12-05)". Clusters come later
and reuse the shared parts named below.

## Intent

A user who deploys a Docker app with TimeOps wants it reachable at `https://shop.example.com` without writing proxy
configuration, and wants to see why a domain does not work yet (DNS not pointed, certificate not issued). Most users
run TimeOps and their apps on one VPS, so the proxy lives on the Docker host next to the apps.

Prior art studied (2026-12-05): self-hosted PaaS tools, hosted PaaS platforms, deploy tools, on-demand TLS in other
proxies. What TimeOps takes and what it does differently is listed in "Prior art" at the end.

## Goals

- A Traefik proxy per Docker host, installed and updated from TimeOps.
- Domains on a Docker app: hostname (+ optional path) → one compose service and port, HTTPS by default.
- A domain change takes effect at once, without restarting the app's containers.
- DNS check per domain (status, the records to create, recheck), certificate status per domain.
- Generated `sslip.io` domains for a quick try without DNS.

## Non-goals (this spec)

- DNS provider automation, wildcard certificates, an "App domain" per host (phases D2–D4 below, designed here only
  enough to keep the seams right).
- Routes to targets that are not a Docker app (a process on the host, TimeOps itself), uploaded certificates (D5).
- Cluster applications (later, `application_domains`).
- Load balancing across Docker hosts, Swarm.

## Anti-goals

- Mounting `docker.sock` into the proxy (root on the host from an Internet-facing container).
- Rewriting the user's compose file to route traffic, or recreating app containers when a domain changes.
- Requesting a certificate for a hostname TimeOps does not know (catch-all routes never carry a resolver: Internet
  scanners would exhaust Let's Encrypt limits, the on-demand TLS failure mode).
- Publishing app ports on the host to reach them (public, and Docker bypasses ufw).
- Any secret (ACME private keys in `acme.json`, DNS tokens) returned by the API or written to a log.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Proxy | **Traefik in a container per Docker host**, file provider only (`--providers.file.directory=/etc/traefik/dynamic --providers.file.watch=true`), ports 80 / 443 (+ 443/udp), `extra_hosts: host.docker.internal:host-gateway`, no Docker provider, no socket | See anti-goals; one route mechanism for every target |
| Proxy life cycle (option X) | The proxy is a **system Docker app** created from a built-in template `timeops-proxy` (`docker_applications.role = proxy`, at most one per host). Install = create + apply; update = change the version input + apply; logs, exec, health, runs as any app | Reuses runs, templates, logs, exec; no host-level run type. Option Y (a host-level proxy feature with its own runs) rejected: duplicate machinery |
| Reaching containers (option A) | The **proxy joins each routed app's networks** (`docker network connect <network> <proxy container>`); upstream = the container name (`<project>-<service>-<n>`, unique per host), all replicas of the service listed. `network_mode: host` services: `http://host.docker.internal:<port>` | No change to the user's compose, no app restart, apps stay isolated from each other. Option B (a shared `timeops-proxy` network injected into the compose file) rejected: rewrites compose, recreates containers, puts all routed services of all apps on one network. Option C (publish ports) rejected: public and bypasses ufw |
| Domain change | **Takes effect at once and lives apart from the app**: saving a domain marks it `route_status = pending` and wakes the route sync, which connects networks, rewrites the app's route file and probes. Domains are **not** app runs: they never take the host's run lock, never wait for or block a plan / apply / uninstall, never mark the app "needs apply", and never change the app's status. Their state is shown only in the app's Domains tab | Decided 2026-12-05 ("app is app, domain is separate"); hot reload; every change audited |
| Route file | One file per app: `$HOME/.timeops/docker/timeops-proxy/dynamic/app-<project>.yaml` (600, temp + rename); removed when the app has no domain or is uninstalled | File provider hot-reloads; one owner per file |
| Certificates (now) | Let's Encrypt **HTTP-01** resolver `letsencrypt` in the proxy's static config; ACME email and a **staging** switch are proxy template inputs. Every domain with `https = true` gets `tls.certResolver`, plus an HTTP router redirecting to HTTPS | Works with no token; staging for tests (rate limits) |
| Certificates (wildcard, D4) | **Traefik holds the DNS token** (DNS-01 resolver `dns`, token from the credentials library written to the proxy's env file, mode 600): renewals keep working while TimeOps is off (desktop). The token must be scoped to one zone | Decided 2026-12-05. **Option B kept for later**: TimeOps runs ACME DNS-01 itself (Certes), uploads cert + key as `tls.certificates`; the token never leaves TimeOps, but TimeOps must run for renewals. Switching is one `ICertificateIssuer` implementation (see "Services") |
| Certificate status | Read by a **TLS probe on the host** over SSH (`openssl s_client -connect 127.0.0.1:443 -servername <host>` → subject, issuer, not-after), never by reading `acme.json` | No private key ever leaves the host or enters TimeOps memory; it checks what is actually served (Traefik's default cert = not issued yet) |
| DNS check | From the Api process against public resolvers (default `1.1.1.1`, `8.8.8.8`, configurable), A **and** AAAA, compared with the host's public addresses. Warns, never blocks a save | Local caches lie; a stale AAAA breaks HTTP-01 (Let's Encrypt prefers IPv6) |
| Public addresses | `docker_hosts.public_ipv4` / `public_ipv6`: detected over SSH when the proxy is installed or on "Detect" (fixed script asking a public echo service), editable. None = the UI says HTTP-01 cannot work there | `servers.host` may be a private IP or a DNS name |
| Generated domains | `<app>-<6 random>.<ipv4 dashed>.sslip.io`, **HTTP only**, DNS check skipped | Shared sslip.io hits Let's Encrypt limits; it is for a quick try |
| Tables | `docker_application_domains` (child of `DockerApp`) now; clusters get their own table later; shared code below | Roadmap decision (one table per runtime) |
| Uniqueness | `unique (docker_host_id, hostname, path)` in the database (path included so `/api` of one app and `/` of another can share a hostname; decided by Claude); the same hostname on another Docker host or a cluster of the workspace is a **warning** | One proxy owns a hostname; DNS points to one place |

## Model

### `docker_applications` (changed)

| Column | Notes |
|---|---|
| `role` | string(20), `app` (default) \| `proxy`. Filtered unique index `(docker_host_id) where role = 'proxy'`. A proxy app cannot have domains, cannot be deleted while another app of the host has domains (409 `DOCKER_PROXY_IN_USE`), and is listed apart in the UI |

### `docker_hosts` (changed)

| Column | Notes |
|---|---|
| `public_ipv4` | string(15), null |
| `public_ipv6` | string(45), null |

### `docker_application_domains` (new, C# `DockerAppDomain`, child entity of the `DockerApp` aggregate)

| Column | Type | Null | Notes |
|---|---|---|---|
| `id`, `workspace_id` | uuid | no | |
| `docker_app_id` | uuid | no | composite FK → `docker_applications`, cascade |
| `docker_host_id` | uuid | no | copied from the app (apps never move host); for the unique index |
| `hostname` | string(253) | no | `Hostname` value object: lowercase, IDN as punycode, no scheme / port / trailing dot; no wildcard in D1 |
| `path` | string(200) | no | `/` default; starts with `/`, no `..`, no query |
| `strip_path` | bool | no | default false; only with a non-root path |
| `service` | string(63) | no | compose service name (must exist in the app's compose at save) |
| `port` | int | no | container port 1..65535; default from the template's connection port or the service's first exposed port |
| `https` | bool | no | default true; false forced for generated domains |
| `redirect_to_id` | uuid | yes | another domain of the same app this one redirects to (308), e.g. apex → www; that target must not redirect itself |
| `generated` | bool | no | sslip.io domain |
| `dns_status` | string(20) | no | `not_checked` \| `ok` \| `mismatch` \| `missing` \| `proxied` \| `skipped` |
| `dns_addresses` | string(500) | yes | JSON list of the A/AAAA values seen last |
| `dns_checked_at` | DateTime | yes | |
| `route_status` | string(20) | no | `pending` (saved, not routed yet) \| `active` (in the route file of a running proxy) \| `failed` \| `waiting_proxy` (no proxy installed / running on the host) \| `inactive` (app not deployed) |
| `route_error` | string(1000) | yes | Last sync error (no secret: hostnames, Docker messages) |
| `route_synced_at` | DateTime | yes | |
| `cert_status` | string(20) | no | `none` (https off) \| `pending` \| `issued` \| `staging` \| `failed` \| `not_checked` |
| `cert_not_after` | DateTime | yes | from the last probe |
| `cert_checked_at` | DateTime | yes | |
| audit columns | | | |

Index `unique (docker_host_id, hostname, path)`; `(workspace_id, hostname)` for the workspace-wide warning. At most
20 domains per app (constant on the entity).

`docker_hosts` also gains `route_sync_owner` (string 200, null) and `route_sync_lease_expires_at` (DateTime, null):
the lease of the route sync (below). No change to `docker_application_runs`: domains are not runs. The history of
domain changes is the audit log (`docker.domain.*`); the last sync outcome is on each domain row.

## Routing

Route file of app `shop` (domain `shop.example.com` → service `web`, port 3000, one replica, https):

```yaml
http:
  routers:
    shop-0-http:
      rule: Host(`shop.example.com`)
      entryPoints: [http]
      middlewares: [timeops-https-redirect]
      service: shop-0
    shop-0:
      rule: Host(`shop.example.com`)
      entryPoints: [https]
      service: shop-0
      tls: { certResolver: letsencrypt }
  services:
    shop-0:
      loadBalancer:
        servers:
          - url: http://shop-web-1:3000
```

- Router names are `<project>-<domain index>` from the domain id order, never the hostname (no escaping issues).
- Path: `&& PathPrefix(`/api`)`, plus a `stripPrefix` middleware when `strip_path`.
- `redirect_to_id`: the router uses a `redirectRegex` middleware to the target hostname instead of a service.
- The shared middleware `timeops-https-redirect` and a catch-all router (priority 1, **no TLS resolver**, answers
  404) live in `dynamic/timeops.yaml`, a TimeOps-owned file that `IDockerRouteSync` writes (idempotent) on every sync.
  The template format stays as it is (inputs + one compose file): Traefik's static configuration is command-line
  flags in the template's compose (entrypoints, file provider, resolver; ACME email and staging are inputs), and
  the `dynamic/` directory is a relative bind mount (`./dynamic`) of the proxy's project directory. *(Builder check,
  decided by Claude: no template file extension needed.)*
- The proxy app is a template app, so it is edited through its inputs only (as every template app); its project
  name `timeops-proxy` and the `./dynamic` mount are fixed by the template.
- The file is rendered by `IProxyRouteRenderer` (pure, unit-tested on YAML output) from `ProxyRoute` records; YAML is
  built with YamlDotNet's serializer, never by string templates, so a hostname cannot inject keys.

### Route sync

The route sync (`IDockerRouteSync`, driven by `DockerRouteSyncWorker`) works per Docker host:

1. Pick a host with domains in `pending` whose lease is free.
2. Connect (pinned host key) → check the proxy (`role = proxy` app deployed and its container running; else every
   pending domain of the host goes `waiting_proxy`, nothing else happens) → for each app with pending domains: join
   the networks of the target services, rewrite `dynamic/app-<project>.yaml` from **all** the app's domains, then
   `dynamic/timeops.yaml` → probe the certificates → mark the domains `active` (or `failed` + `route_error`).
3. Every step is idempotent: the file is rebuilt from the database each time, joining a joined network is a no-op.
   Two syncs of one host never run at once (the host's route sync lease, `.claude/rules/jobs.md`), but a sync never
   waits for an app run and an app run never waits for a sync.

The worker wakes on a save (in-process signal) and every 30 seconds for pending domains (expired lease, restart).
"Sync now" on the Domains tab marks the app's domains `pending`.

How app and proxy events reach the domains (no domain check inside app runs, only a mark or a best-effort cleanup):

| Event | Effect on domains |
|---|---|
| Domain saved / deleted | That app's domains → `pending` (deleting the last one removes the app's file) |
| App apply succeeded | The app's domains → `pending` (an `up` may recreate a network); the apply run itself does not route and cannot fail because of routing |
| App uninstall | Before `Down`, best effort and logged in the uninstall run: remove the route file, disconnect the proxy from the app's networks (else `compose down` cannot remove them). Then the domains → `inactive` |
| App not deployed | Domains are saved as `inactive`; the first successful apply makes them `pending` |
| Proxy apply succeeded | Every domain of the host's deployed apps → `pending` (a new proxy container joined no network) |
| Proxy missing / stopped | Domains → `waiting_proxy`; installing or starting the proxy makes them `pending` |

Failure rules *(builder check, decided by Claude)*:

- A domain can always be saved: no proxy, a stopped proxy or a busy host only change its `route_status`.
- An app run never fails because of domains; the only domain work inside a run is the uninstall's best-effort cleanup.
- Proxy install refuses when the host's ports 80 / 443 are taken by another process or container, or when a
  `timeops-proxy` project exists that TimeOps did not start (`EnsureOwnedAsync`). Known limitation: one machine
  registered as two Docker hosts (two workspaces, or two server rows) shares one proxy at most; the second install
  fails on the port check.

Networks to join: those of the target service's containers (`docker inspect`, through the existing Docker API over
`dial-stdio`). Joining an already joined network is a no-op.

## Proxy state

How TimeOps knows a host has a proxy is **one function**: `IDockerProxyLocator.GetAsync(workspaceId, hostId, live, ct)`
→ `DockerProxyState` (`NotInstalled` | `Running` | `Stopped` | `Unhealthy`, plus the proxy app id, version, checked
at). Every caller goes through it: the route sync (`live = true`), the Proxy card and the Domains tab banner
(`live = false`, stored state), proxy install (refuses unless `NotInstalled`). Nothing else reads `role = proxy` or
the proxy container. Changing how a proxy is found (adopting an existing Traefik, Caddy, another state source)
changes only its implementation. What the first implementation reads:

| State | Source |
|---|---|
| Not installed | Database: no `docker_applications` row with `role = proxy` and `deployed = true` on the host. No SSH needed |
| Running / stopped / unhealthy | The proxy app's containers, like any Docker app: `containers_json` and `app_health`, refreshed after each run, on "Refresh" and by `DockerAppHealthWorker`. Shown on the Docker host's Proxy card |
| Live check before routing | Each route sync reads the proxy container's state through the Docker API (`dial-stdio` over SSH) right before writing; not `running` = the host's pending domains go `waiting_proxy` |
| Another proxy on the host | Proxy install checks ports 80 / 443 on the host (`ss -ltnp` and containers publishing them) and refuses (`DOCKER_PROXY_PORTS_TAKEN`) naming the process or container. TimeOps never takes over a proxy it did not create; adopting an existing Traefik is a possible later feature |

UI: the Docker host page's Proxy card (Not installed → "Install proxy"; Running with version and last check;
Stopped; Unhealthy; link to the `timeops-proxy` app). The Domains tab shows a banner with that link while any domain
is `waiting_proxy`.

## DNS check

- `CheckAsync(domain)` resolves A and AAAA through each configured resolver until one answers (5 s budget), then:
  - generated domain → `skipped`;
  - no records → `missing`;
  - every A equals `public_ipv4` and every AAAA equals `public_ipv6` → `ok`;
  - an address in Cloudflare's published ranges → `proxied` (shown as "through Cloudflare proxy", counts as OK);
  - otherwise → `mismatch`; an AAAA present while the host has no public IPv6 is a mismatch with a hint
    ("remove the AAAA record").
- Runs on save, on "Recheck" (one domain) and "Check all" (the app), and by each route sync before it writes routes
  (never fatal). The detail page re-checks domains not `ok` every 2 minutes while it is open. No
  background worker.
- **"DNS entries" dialog**: only domains not `ok` / `skipped`; rows Type / Name / Value (A → `public_ipv4`, AAAA →
  `public_ipv6` only when the host has one), copy per row, "Copy all" as BIND zone lines, "Recheck". When a
  certificate failed while DNS is `ok`: a hint about port 80 and CAA (`0 issue "letsencrypt.org"`).

## Certificate status

`ProbeAsync(host, hostnames)` runs one fixed script on the host: for each hostname (base64 variables)
`openssl s_client -connect 127.0.0.1:443 -servername "$h"` piped to `openssl x509 -noout -subject -issuer -enddate`.
Mapping: subject = Traefik's default certificate → `pending` (or `failed` after 10 minutes with DNS `ok`); issuer
contains `(STAGING)` → `staging`; otherwise `issued` with `cert_not_after`. Run after each route sync, on "Recheck",
and by the existing `DockerAppHealthWorker` once a day for routed apps (renewal failures show before expiry: less than
14 days left = warning). Missing `openssl` on the host = `not_checked` with a hint.

## Services (SOLID seams)

Each responsibility is one interface in `TimeOps.Application/Features/DomainNames/` (shared, runtime-neutral) or
`…/Features/Docker/` (Docker-specific); implementations in Infra. Swapping a provider changes one registration.

| Interface | Responsibility | Implementation now | Later |
|---|---|---|---|
| `Hostname` (value object, Domains) | Parse / normalize / validate a hostname; IDN → punycode | — | clusters reuse it |
| `IDnsResolver` (Application/Abstractions) | Resolve A / AAAA through given servers | `DnsClientResolver` (DnsClient NuGet) | — |
| `IDomainDnsChecker` (Features/DomainNames) | Turn records + expected addresses into a `DnsCheckResult` (status, addresses, hint); pure apart from the resolver | `DomainDnsChecker` | clusters (expected = ingress addresses) |
| `IDnsRecordSuggester` (Features/DomainNames) | The records to create (dialog, BIND text) | `DnsRecordSuggester` | DNS provider "configure automatically" (D3) reuses the list |
| `IGeneratedDomainFactory` (Features/DomainNames) | sslip.io names now; `<app>.<app domain>` in D2 | `SslipDomainFactory` | `AppDomainFactory` (D2), chosen per host |
| `IProxyRouteRenderer` (Features/Docker) | `ProxyRoute` list → route file text | `TraefikRouteRenderer` | `CaddyRouteRenderer` if Caddy is ever added |
| `ICertificateIssuer` (Features/DomainNames) | Which resolver / TLS block a route gets, and what the proxy template needs (inputs, env) | `TraefikHttpChallengeIssuer` | `TraefikDnsChallengeIssuer` (D4, token in the proxy); option B `TimeOpsAcmeIssuer` (uploads certs) |
| `ICertificateProbe` (Features/Docker) | Served certificate per hostname | `SshTlsProbe` (script) | — |
| `IPublicAddressDetector` (Features/Docker) | The host's public IPv4 / IPv6 | `SshPublicAddressDetector` (script) | — |
| `IDockerRouteSync` (Features/Docker) | One host's sync (networks, route files, probe, statuses) and the uninstall cleanup of one app; driven by `DockerRouteSyncWorker` | `DockerRouteSync` | — |
| `IDockerAppDomainService` (Features/Docker) | Use cases: list / add / update / delete / generate domains of an app; validation, uniqueness, workspace warning, "sync now"; marks domains `pending` and wakes the sync | `DockerAppDomainService` | — |
| `IDomainCheckService` (Features/DomainNames) | Use cases: recheck one / all, DNS entries of an app; stores results through the repository | `DomainCheckService` | clusters |
| `IDockerProxyLocator` (Features/Docker) | The one answer to "does this host have a proxy, and is it running" (`DockerProxyState`), stored or live | `DockerProxyLocator` (the `role = proxy` app + its container state) | adopting an existing Traefik, another proxy kind |
| `IDockerProxyService` (Features/Docker) | Use cases: proxy status of a host, install (creates the system app + apply run), detect / set public addresses | `DockerProxyService` | — |
| `IDnsProvider` (Application/Abstractions, D3) | Zones, create / delete records (only records TimeOps created: `managed_dns_records.owned`) | — | `CloudflareDnsProvider` |

Rules: services stay one use case per method (AGENTS.md); the engine `TimeOps.Docker` gains only scripts and client
methods (network connect / disconnect via the Docker API, route file write / remove, TLS probe, public address);
nothing in `TimeOps.Docker` knows about domains. Constants (resolver names, statuses, file names, router prefixes)
live once, next to their type.

## Api (sketch)

- `GET/POST …/docker-apps/{appId}/domains`, `PUT/DELETE …/domains/{domainId}`, `POST …/domains/generate`
- `POST …/docker-apps/{appId}/domains/sync` (mark pending, wake the sync)
- `POST …/docker-apps/{appId}/domains/check` (all) and `…/domains/{domainId}/check` (one; DNS + certificate)
- `GET …/docker-apps/{appId}/domains/dns-entries` (records to create; `?format=bind`)
- `GET/POST …/docker-hosts/{hostId}/proxy` (status / install), `PUT …/docker-hosts/{hostId}/public-addresses`,
  `POST …/docker-hosts/{hostId}/public-addresses/detect`

Errors (catalog `DockerErrors` / `DomainErrors`): `DOMAIN_INVALID`, `DOMAIN_TAKEN` (same host + path on this Docker
host), `DOMAIN_SERVICE_UNKNOWN`, `DOMAIN_REDIRECT_INVALID`, `DOMAIN_LIMIT`,
`DOCKER_PROXY_IN_USE`, `DOCKER_PROXY_EXISTS`, `DOCKER_PROXY_PORTS_TAKEN`. No proxy state ever refuses a domain save. Every change is audited (`docker.domain.*`).

## UI (sketch)

Docker app page, new **Domains** tab:

```
Domains                [Sync now] [Check all DNS] [DNS entries] [+ Add domain]
Domain                    Service:port  HTTPS  Redirect   Route        DNS          Certificate
https://shop.example.com  web:3000      on     —          ● Active     ● OK         ● Issued (Mar 3)
https://www.shop…         web:3000      on     → shop…    ◌ Pending    ● Mismatch   ○ Pending
http://shop-k3x9qa.1-2-3-4.sslip.io      off    —          ● Active     — Skipped    —
```

Add domain dialog: hostname, path (+ strip), service (select from the compose services), port, HTTPS, redirect to;
"Generate domain" fills a sslip.io name. Saving shows the DNS result at once; the Route column moves from Pending to Active within seconds (the tab polls
while a domain is pending). The app's header, status and "needs apply" never show domain state.

Docker host page, new **Proxy** card: not installed → "Install proxy" (ACME email, staging); installed → version,
state, link to the proxy app, public IPv4 / IPv6 with "Detect".

## Phases

- **D1 (this spec)**: `Hostname`, proxy template + system app, public addresses, `docker_application_domains`,
  route sync worker (+ uninstall cleanup, pending marks from app / proxy applies), DNS check + DNS entries, HTTP-01 certificates +
  probe, sslip.io domains, Domains tab, Proxy card, docs (api, user guide, database ERD).
- **D2**: "App domain" per Docker host (`apps.example.com`, the user creates `*.apps.example.com` once); new apps get
  `<app>.apps.example.com`; per-subdomain HTTP-01 certificates.
- **D3**: credential kind `dns_provider` (Cloudflare first, token scoped to `Zone:DNS:Edit`), `managed_dns_records`
  (with `owned`: delete only what TimeOps created), "Configure DNS automatically" on a domain, wildcard record for the
  app domain.
- **D4**: wildcard certificate `*.apps.example.com` through DNS-01, Traefik holding the token (option B noted above).
- **D5**: host routes (`docker_host_routes`: hostname → target URL), TimeOps' own route, uploaded certificates.
- **Clusters (later)**: `application_domains`, `unique (cluster_id, hostname)`; reuses `Hostname`,
  `IDomainDnsChecker`, `IDnsRecordSuggester`, `IDnsProvider`; certificates through cert-manager (the same
  `dns_provider` credential for a DNS-01 ClusterIssuer) or the k3s Traefik.

## Implemented in D1 (2026-12-05)

Calls made while building D1 (`docs/superpowers/plans/2026-12-05-docker-domains-d1.md`):

- The runtime-neutral code lives in `Features/DomainNames` (Application) and `Infra/DomainNames` /
  `Infra/Services/DomainNames`: a `Domains` namespace would collide with the `TimeOps.Domains` project.
- **Certificate probe** (done later, spec `2026-12-06-certificates-design.md` C1): first shipped as
  `PendingCertificateProbe` (always `not_checked`), replaced by `DockerCertificateProbe`. The HTTP-01 resolver is configured
  (`TraefikHttpChallengeIssuer`, resolver `letsencrypt`, staging through the proxy template's `ca_server` input).
  "Certificate status" above is the design for the probe.
- `IPublicAddressDetector` is `DockerClient.PublicAddressesAsync` (`api.ipify.org` / `api6.ipify.org` from the host,
  curl else wget); no separate interface.
- No catch-all router: an unknown hostname gets Traefik's own 404.
- `docker_application_domains.change_token` (concurrency token, new on each user change): the route sync saves its
  result only if the user did not change the domain meanwhile, and the run hooks mark domains with bulk updates after
  the run finished (a domain saved during a run is never failed by that run).
- The route sync worker runs a round when signalled (`IDockerRouteSyncSignal`, in memory) or every
  `Domains:RouteSyncIntervalSeconds` (30); DNS resolvers and budget from `ISettingsService.GetDomains()`. Since
  2026-12-07 the sync runs on the transactional outbox (`docs/outbox.md`, `docs/docker-route-sync.md`): a change
  enqueues the host's sync in its own save; the worker only sweeps.
- D2 shipped as **base domains** (spec `2026-12-07-base-domains-design.md`): a generic `base_domains` table (Docker
  host now, cluster later) instead of one "App domain" column per host, several per host with one default.
- The proxy app's Domains tab shows only an explanation (no add / generate buttons, since 2026-12-07): the tab
  recognises the proxy by `proxy.appId` of its own list response. The Api still refuses with `DOMAIN_PROXY_APP`.

## Left to the builder

- Exact Traefik image tag of the template (a current v3.x), the proxy template's other inputs.
- The public echo endpoints of `IPublicAddressDetector` (two, for redundancy) and its fallback when outbound HTTP is
  blocked (leave the fields empty).
- Router / middleware naming details beyond the rules above; YAML layout of the route file.
- Cloudflare IP ranges: a constant list in code, refreshed with releases.

## Prior art

| Seen in | Taken | Changed |
|---|---|---|
| Traefik-based self-hosted PaaS | Traefik per server, file directory watched, `host-gateway`, DNS check with public resolvers and Cloudflare awareness, "DNS entries" dialog + recheck, `owned` DNS records | No socket / labels; domains as rows instead of a comma-separated `fqdn` plus JSON columns; no TLS resolver on the catch-all; sslip.io domains skipped in DNS entries; A **and** AAAA checked; certificate status shown apart from DNS |
| File-based self-hosted PaaS | One file per app, hot reload without redeploy, per-domain path / strip path / port / HTTPS, sslip.io HTTP only | Status columns and checks it lacks |
| Hosted PaaS platforms | Status per domain, the exact records to create, apex ↔ www redirect, CAA hint | No TXT ownership proof (one installation = one owner) |
| Deploy tools | Let's Encrypt needs the domain on one server | Stated in the UI requirements |
| Caddy on-demand TLS | — | Not used: certificates only for known hostnames |
