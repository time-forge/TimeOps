# Proxy and domains

How TimeOps puts an application on a domain: which proxy receives the traffic, how TimeOps tells it about a domain,
and what happens, step by step, when a domain is added. Status: Docker hosts ✅ (phase D1), Kubernetes clusters —
later.

- Design and decisions: `docs/superpowers/specs/2026-12-05-docker-domains-design.md` (phases D1–D5).
- API: `docs/api/docker.md` "Proxy of a Docker host" and "Domains of a Docker application".
- Tables: `docs/database.md` `docker_application_domains`, `docker_hosts`, `docker_applications.role`.
- Code rules: `.claude/rules/docker.md` "Proxy and domains". How to use it: `docs/user-guide/docker-apps.md` "Domains".

## Overview

Every Docker host that serves domains runs **one Traefik container**, the host's proxy. It listens on ports 80 and 443,
picks the application by the request's hostname, and gets Let's Encrypt certificates itself. TimeOps never sits in the
traffic path: it only **writes Traefik's route files on the host over SSH**. Traefik watches those files and reloads.

```mermaid
flowchart LR
    user([Browser]) -- "1. DNS: shop.example.com → host IP" --> dns[(Public DNS)]
    user -- "2. HTTP(S) :80 / :443" --> traefik

    subgraph host["Docker host (VPS)"]
        direction TB
        traefik["Traefik container<br/>app timeops-proxy (role = proxy)"]
        files[/"~/.timeops/docker/timeops-proxy/dynamic/<br/>timeops.yaml · app-shop.yaml · app-blog.yaml"/]
        acme[/"…/timeops-proxy/acme/acme.json<br/>certificates"/]
        shop["shop-web-1<br/>(network shop_default)"]
        blog["blog-web-1<br/>(network blog_default)"]
        files -- "watch (mounted read-only)" --> traefik
        traefik -- "Host: shop.example.com" --> shop
        traefik -- "Host: blog.example.com" --> blog
        traefik --- acme
    end

    subgraph timeops["TimeOps (Api)"]
        direction TB
        api["Domains API<br/>DockerAppDomainService"]
        db[(Database<br/>docker_application_domains)]
        worker["OutboxWorker<br/>→ DockerRouteSyncHandler → DockerRouteSync"]
        api --> db
        worker --> db
    end

    worker -- "SSH: write route files" --> files
    worker -- "SSH → Docker API: join the proxy to app networks" --> traefik
    traefik -- "ACME HTTP-01" --> le[(Let's Encrypt)]
```

Four ideas carry the design:

1. **The proxy is a Docker application.** `timeops-proxy` is created from a hidden template by "Install proxy" and runs
   like any app (plan, apply, logs, exec, health), marked `role = proxy`.
2. **File provider, no labels, no `docker.sock`.** Traefik reads routes from a directory. Routing by Docker labels
   would need the Docker socket in an Internet-facing container (root on the host) and a recreate of the application
   for every domain change.
3. **A domain lives apart from its application.** Saving a domain never runs or restarts the application. A background
   worker (the **route sync**) applies it within seconds.
4. **Agentless.** Nothing of TimeOps runs on the host. If TimeOps stops, Traefik keeps serving the files it has and
   renews certificates; only changes wait.

### Who does what

| Change | Done by | Takes effect |
|---|---|---|
| Add, edit, delete a domain | TimeOps writes the app's route file; Traefik reloads it (`--providers.file.watch`) | Seconds, no restart |
| Reach a new application's containers | TimeOps connects the proxy container to the app's networks (Docker API over SSH) | Before the file is written |
| First certificate, renewals | Traefik (ACME HTTP-01 on port 80, stored in `acme.json`) | First request after the route loads; renewal before expiry |
| CA (staging / production), email, Traefik version | Proxy app's Configuration + **Apply** (compose recreates the container) | After the apply; routes stay (they are files) |

## Docker hosts (implemented)

### The proxy app

"Install proxy" (Docker hosts page) checks that ports 80 / 443 are free, detects the host's public addresses,
creates `dynamic/` as the SSH user, renders the template and starts the apply run. The rendered compose
(`~/.timeops/docker/timeops-proxy/compose.yaml`) configures Traefik with command-line flags; there is no `traefik.yml`:

```yaml
services:
  traefik:
    image: "traefik:v3.6"
    command:
      - "--entrypoints.http.address=:80"
      - "--entrypoints.https.address=:443"
      - "--providers.file.directory=/etc/traefik/dynamic"   # routes come from this directory
      - "--providers.file.watch=true"                       # reload when a file changes
      - "--certificatesresolvers.letsencrypt.acme.httpchallenge.entrypoint=http"
      - "--certificatesresolvers.letsencrypt.acme.storage=/acme/acme.json"
      - "--certificatesresolvers.letsencrypt.acme.caserver=<production or staging>"
      # no --providers.docker
    ports: ["80:80", "443:443", "443:443/udp"]
    volumes:
      - ./dynamic:/etc/traefik/dynamic:ro
      - ./acme:/acme
```

| | Ordinary app | Proxy app |
|---|---|---|
| Created by | Docker apps page (template or compose) | "Install proxy" only; its template is hidden and refused on create |
| Per host | any number | at most one (filtered unique index) |
| Domains | yes | none (`DOMAIN_PROXY_APP`) |
| Delete | after uninstall | refused while the host has domains (`DOCKER_PROXY_IN_USE`) |
| After a successful run | its domains become `pending` | every domain of the host becomes `pending` |

### Files on the host

```
~/.timeops/docker/timeops-proxy/          # the SSH user's home; directory 700
├── compose.yaml                          # rendered template (static config)
├── dynamic/                              # → /etc/traefik/dynamic (read-only in the container); written by the route sync only
│   ├── timeops.yaml                      # shared middleware: timeops-https-redirect
│   ├── app-shop.yaml                     # every route of application "shop"
│   └── app-blog.yaml
└── acme/acme.json                        # certificates and private keys (written by Traefik as root)
```

One file per application keeps a sync of one app from touching another's routes. Files are written to a temporary
`.route.XXXXXX` and renamed (atomic: Traefik never reads half a file; it ignores the temporary name). A file of an app
that has no routable domain left is removed. Do not edit these files by hand: the next sync rewrites them.

### Adding a domain, step by step

```mermaid
sequenceDiagram
    autonumber
    actor U as User
    participant API as Api · DockerAppDomainService
    participant DB as Database
    participant W as OutboxWorker · DockerRouteSync
    participant H as Docker host (SSH)
    participant T as Traefik
    participant LE as Let's Encrypt

    U->>API: POST /docker-apps/{id}/domains {hostname, service, port, https}
    API->>API: validate · Hostname.TryParse · service in compose · unique per host · redirect rules
    API->>API: DNS check (public resolvers, a warning only)
    API->>DB: insert domain: pending (app deployed) or inactive + outbox message docker.route_sync (one save)
    API-->>U: 201 domain (route "syncing")
    API->>W: IOutboxSignal.Notify()

    W->>DB: claim the host's outbox messages · claim the host's lease
    W->>H: is the proxy running? (else: waiting_proxy)
    W->>H: write dynamic/timeops.yaml
    loop each application with domains
        W->>H: compose ps (running containers of each service)
        W->>H: Docker API: inspect networks · connect proxy to them
        W->>H: write dynamic/app-<app>.yaml (temp file + rename)
    end
    W->>H: remove stale app-*.yaml
    W->>DB: route_status active / failed (+ error) · release the lease
    H-->>T: file changed (inotify)
    T->>T: reload routers (no restart)

    U->>T: first HTTPS request for the hostname
    T->>LE: ACME order · HTTP-01 challenge on :80
    LE->>T: GET /.well-known/acme-challenge/…
    T->>T: store certificate in acme.json · serve it
```

What the generated file holds for one HTTPS domain and one generated sslip.io name of the same application:

```yaml
# Written by TimeOps (route sync). Do not edit: the next sync rewrites it.
http:
  routers:
    shop-0-http:                                  # port 80: redirect to HTTPS
      rule: Host(`shop.example.com`)
      entryPoints: [http]
      middlewares: [timeops-https-redirect]
      service: shop-0
    shop-0:                                       # port 443 with a Let's Encrypt certificate
      rule: Host(`shop.example.com`)
      entryPoints: [https]
      service: shop-0
      tls: { certResolver: letsencrypt }
    shop-1:                                       # sslip.io: HTTP only, no certificate
      rule: Host(`shop-4j8ybp.203-0-113-10.sslip.io`)
      entryPoints: [http]
      service: shop-1
  services:
    shop-0:
      loadBalancer:
        servers: [{ url: "http://shop-web-1:80" }] # container name: resolved on the joined network
    shop-1:
      loadBalancer:
        servers: [{ url: "http://shop-web-1:80" }]
```

- The upstream is the **container name and container port**, not an IP (container IPs change on recreate) and not a
  published port: the application needs no `ports:` at all, and must not publish 80 / 443 (they belong to the proxy).
- A path (`/api`) adds `PathPrefix(...)`, optionally a `stripPrefix` middleware. A redirect domain gets a
  `redirectRegex` middleware and Traefik's `noop@internal` service.
- A service on `network_mode: host` is reached through `host.docker.internal`; `container:` / `none` modes fail with a
  reason. Routes are built as objects and serialized (YamlDotNet), never by text substitution.
- No catch-all router: an unknown hostname gets Traefik's 404 and default certificate, and no certificate order.

### Route status

```mermaid
stateDiagram-v2
    [*] --> pending: saved (app deployed)
    [*] --> inactive: saved (app not deployed)
    pending --> active: sync wrote the route
    pending --> failed: service has no running container / unreachable network mode
    pending --> waiting_proxy: no proxy, or proxy not running
    pending --> pending: SSH or host error (retried, error shown)
    pending --> inactive: sync found the app not deployed
    inactive --> pending: app applied
    active --> pending: domain edited · Sync routes · app or proxy applied · app uninstalled
    failed --> pending: domain edited · Sync routes · app applied
    waiting_proxy --> pending: proxy installed or applied
```

Runs never write routes; they only mark domains `pending` after they finish and wake the sync:

| Run | Effect on domains |
|---|---|
| App apply (succeeded) | the app's domains → `pending` (containers may have new names or networks) |
| App uninstall (succeeded) | removes the app's route file and disconnects the proxy first (best effort), then its domains → `pending`; the sync records `inactive` and removes a file a racing sync wrote |
| Proxy apply (succeeded) | every domain of the host → `pending` |
| Plan, failed or cancelled runs | nothing |

### Reliability

- **The database is the source of truth.** Every domain change saves an outbox message for its host in the same
  transaction ([outbox.md](outbox.md), [docker-route-sync.md](docker-route-sync.md)); the wake-up signal is in memory
  only. A restart picks up unfinished messages (expired lease → pending again), and a sweep every
  `Domains:RouteSyncIntervalSeconds` (30 s) enqueues hosts that still have `pending` domains. A sync rebuilds every
  file from the database: running it twice gives the same files.
- **One sync per host at a time:** a lease on `docker_hosts` (`route_sync_owner`, 5 minutes). If the Api dies during
  a sync, that host waits until the lease expires; other hosts are not affected.
- **A user change wins over a running sync:** each domain has a `change_token`; a sync that read an older version
  does not overwrite the newer `pending` state, and the next round applies it.
- **Traffic does not depend on TimeOps:** Traefik serves its files and renews certificates while TimeOps is down.

### sslip.io and real domains

The route, network join and file are the same. Two things differ:

| | Generated (`<app>-xxxxxx.<a-b-c-d>.sslip.io`) | Your domain |
|---|---|---|
| DNS | sslip.io answers the IP written in the name: nothing to create | an `A` (and optionally `AAAA`) record to the host's public address; "DNS records" lists them |
| TLS | HTTP only (one `http` router) | HTTPS by default: an `https` router with `certResolver` and an `http` router redirecting to it; HSTS (optional, per domain) adds a `<router>-hsts` `headers` middleware (`stsSeconds` one year) to the `https` router, defined in the app's file so older shared files need no change |
| DNS check | skipped | `ok` / `mismatch` / `missing` / `proxied` (Cloudflare range); a warning, never blocks a save |

### Base domains

A **base domain** (`apps.example.com`, table `base_domains`, spec `2026-12-07-base-domains-design.md`) saves a DNS
change per application: the user creates one wildcard record `*.apps.example.com` → the host's public address, adds
the base domain under **Infrastructure → Domains → Base domains**, and the Add domain dialog offers `<name>.apps.example.com`.
"Generate domain" uses the host's default base domain (`<app>.apps.example.com`, HTTPS) and falls back to sslip.io
without one. Nothing changes on the proxy side: a name under a base domain is an ordinary domain with its own route
and its own HTTP-01 certificate (wildcard certificates are D4). The wildcard check resolves a random name
(`timeops-check-xxxxxxxx.apps.example.com`) that only a wildcard record answers.

### TimeOps' own domain (instance domain)

When TimeOps runs on a Docker host it manages (installed with `deploy/docker/install.sh`), the host's proxy can give
TimeOps itself a domain: **Settings → Instance domain** (spec `2026-12-07-instance-domain-design.md`). install.sh runs
TimeOps as the compose project `timeops` (service and container `timeops`, network `timeops_default`), so TimeOps is
simply the hidden system application `timeops` (role `instance`) of that host: it is never planned or applied (the
stored compose file is a stub naming the service), and its one domain is an ordinary row. The route sync finds the
container with `compose -p timeops ps`, joins `timeops_default` and routes to `http://timeops:8080`, exactly as for an
application; nothing in the sync knows about it. Saving checks over SSH that the container runs on the chosen host
(`INSTANCE_DOMAIN_NOT_HERE` otherwise). TimeOps stays reachable on its port.

### Certificates

- **HTTP-01** through Traefik: Let's Encrypt must reach `http://<domain>/.well-known/acme-challenge/` on port 80 of
  this host. DNS has to point here first, and port 80 must be open (also on IPv6 when an `AAAA` record exists: Let's
  Encrypt prefers IPv6).
- Test with the **staging** CA (untrusted, no rate limits). To switch: Docker hosts → proxy → Settings → "Switch to
  production" (`PUT …/proxy/certificate-authority`). TimeOps moves `acme/acme.json` aside on the host (kept as
  `acme-<UTC>.json.bak`; `sudo -n` when root owns it, else a 409 with the command to run), re-renders the proxy app's
  `ca_server` and starts its apply run, so every HTTPS domain requests a new certificate. If Traefik obtains a
  certificate between the move and the restart it writes a new store from memory: the status still shows `staging`
  and the switch can be repeated.
- **Status** (spec `2026-12-06-certificates-design.md` C1): `DockerCertificateProbe` opens one SSH session per host,
  forwards a loopback port to the host's `127.0.0.1:443` and does one TLS handshake per hostname with SNI
  (`TlsInspector`, nothing installed on the host, no key read). `CertificateClassifier` maps what was served:
  Traefik's default certificate or a name not covered → `pending`; issuer with `(STAGING)` → `staging`; expired →
  `failed`; otherwise `issued` (issuer and expiry stored). An unreachable host or proxy is `not_checked` and keeps the
  last known status.
- **When**: after each route sync of a host, on "Recheck" (DNS first, then the certificates of active HTTPS domains),
  and by `DockerCertificateWorker` (every `Domains:CertificateCheckIntervalSeconds`, default 30 s): `pending` domains
  every round, `not_checked` ones every 5 minutes, the others once a day. It saves with the change token, so a user's
  edit made during a probe wins.
- **Renewal**: Traefik renews each certificate 30 days before it ends and retries daily, serving the old one meanwhile.
  Each probe stores `cert_renew_by` (expiry − min(30 days, a third of the lifetime) + `Domains:CertificateRenewalGraceDays`,
  default 3); a certificate still served after it is **renewal overdue**: same status, the proxy's last ACME log line for
  the hostname in `cert_error`, a hint, a Domains page filter. Nothing is forced on the host.
- `pending` for longer than `Domains:CertificateIssueTimeoutMinutes` (default 10) becomes `failed`; the error is the
  proxy's last log line about that hostname's ACME order (fixed script, hostname as a variable, `grep -F`). A hint
  (`CertificateHints`) says what to do: DNS, CAA, port 80 / CDN proxy, rate limit, staging.
- Every domain of the workspace with its certificate: Infrastructure → Domains (`GET /domains`, `docs/api/domains.md`).

### Ownership of `dynamic/`

A bind mount source that does not exist at `compose up` is created by Docker **as root**, and the SSH user could then
not write routes. Install therefore writes `dynamic/timeops.yaml` before the proxy's first `up`, and every apply run of
the proxy app writes it again before `up` (a server reinstalled under an installed proxy, the dialog's **Apply proxy**
when the proxy is stopped or unhealthy). A directory that
already belongs to root is taken back with `sudo -n chown`; without passwordless sudo the domains stay `pending` with
a `routeError` giving the command to run.

### Looking at it on the server

As the SSH user TimeOps uses:

```bash
cat ~/.timeops/docker/timeops-proxy/compose.yaml                 # static config (flags)
ls -la ~/.timeops/docker/timeops-proxy/dynamic/                  # route files
cat ~/.timeops/docker/timeops-proxy/dynamic/app-shop.yaml
docker exec timeops-proxy-traefik-1 ls /etc/traefik/dynamic      # the same files, as Traefik sees them
docker logs --tail 100 timeops-proxy-traefik-1                   # reload and ACME errors
```

### Other proxies (later)

Traefik is the only proxy. Caddy or nginx would keep the route sync, tables and API and change: the template, the
route renderer (`IProxyRouteRenderer`: Caddyfile / `server {}` blocks), a reload step after writing (Traefik watches;
Caddy and nginx need `caddy reload` / `nginx -s reload` through a container exec), and the certificate issuer (Caddy
has ACME built in; nginx has none, so it waits for TimeOps-issued certificates, D4). A `proxy_kind` on the proxy app
would select them.

## Kubernetes clusters (later)

Not built. Clusters already have a proxy: their **ingress controller** (Traefik in k3s, or ingress-nginx). Domains
of Kubernetes applications will:

- live in their own table, `application_domains`, unique per cluster (a domain is still apart from the application's
  runs);
- be applied as Kubernetes objects (`Ingress`, or Gateway API `HTTPRoute`) with server-side apply through the cluster
  API, not as files over SSH; no network join is needed (Services are cluster-wide);
- get certificates from cert-manager (a `ClusterIssuer`, HTTP-01 now, DNS-01 with the same DNS provider credential
  later) or from the k3s Traefik's ACME;
- compare DNS with the ingress controller's external addresses instead of the host's public address.

What is shared and what is per runtime:

| Shared (`Features/DomainNames`) | Docker (`Features/Docker`) | Kubernetes (later) |
|---|---|---|
| `Hostname`, `DomainErrors`, route / DNS / certificate statuses | `DockerAppDomainService`, `docker_application_domains` | an application domain service, `application_domains` |
| `IDomainDnsChecker`, `IDnsResolver` | expected address: the host's public IPv4 / IPv6 | expected address: the ingress controller's |
| `IDnsRecordSuggester`, `IGeneratedDomainFactory` | `IDockerProxyLocator` (system app) | an ingress locator (controller, `IngressClass`, addresses) |
| `ICertificateIssuer`, `ICertificateProbe` (ports), `ITlsInspector` + `CertificateClassifier` | `TraefikHttpChallengeIssuer`; `DockerCertificateProbe` (TLS through an SSH forward) | cert-manager issuer; probe reads `Certificate` status |
| | `IDockerRouteSync` + `IProxyRouteRenderer` (files over SSH) | a sync applying `Ingress` / `HTTPRoute` objects |

There is deliberately no single "proxy" interface over both: routing a hostname is the only thing they share; how a
route is identified, applied, locked and reported differs.

## Code map (Docker)

| Piece | Where |
|---|---|
| Entity, hostname | `TimeOps.Domains/Entities/DockerAppDomain.cs`, `Hostname.cs`; `DockerApp.AddDomain` / `UpdateDomain` / `RemoveDomain` |
| Domain use cases | `IDockerAppDomainService` → `Infra/Services/Docker/DockerAppDomainService.cs`; DNS: `IDomainCheckService` → `Infra/Services/DomainNames/DomainCheckService.cs` |
| Proxy use cases | `IDockerProxyService` → `DockerProxyService.cs`; `IDockerProxyLocator` → `DockerProxyLocator.cs`; constants `Application/Features/Docker/DockerProxy.cs`; template `Templates/timeops-proxy.yaml` |
| Route sync | outbox `docker.route_sync` → `Infra/Services/Docker/DockerRouteSyncHandler.cs` (host lease) → `IDockerRouteSync` → `Infra/Services/Docker/DockerRouteSync.cs`; sweep `Api/Workers/DockerRouteSyncWorker.cs`; see [docker-route-sync.md](docker-route-sync.md) |
| Traefik specifics | `Infra/DomainNames/TraefikRouteRenderer.cs`, `TraefikHttpChallengeIssuer.cs` |
| Host operations | `TimeOps.Docker/DockerClient.Proxy.cs` (route files, port check, public address, `DockerApiSession` network connect), scripts in `DockerScripts.cs` |
| DNS | `Infra/DomainNames/DnsClientResolver.cs`, `DomainDnsChecker.cs`, `DnsRecordSuggester.cs`, `SslipDomainFactory.cs` |
| Base domains | `TimeOps.Domains/Entities/BaseDomain.cs`; `IBaseDomainService` → `Infra/Services/DomainNames/BaseDomainService.cs`; `IBaseDomainRepository`; default used by `DockerAppDomainService.GenerateAsync` |
| Endpoints | `Api/Endpoints/DockerDomainEndpoints.cs`, `BaseDomainEndpoints.cs` |
| UI | `frontend/src/components/docker/docker-domains.tsx` (Domains tab), `docker-proxy.tsx` (Proxy column and dialog), `components/domains/base-domains.tsx` (Base domains tab) |
