# Docker domains D1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Domains on Docker apps routed by a Traefik system app per Docker host, with DNS checks, a route sync worker
and Let's Encrypt HTTP-01 configuration; certificate status is a TODO service.

**Architecture:** Runtime-neutral domain logic in `TimeOps.Application/Features/DomainNames` (hostname, DNS check, record
suggestions, generated names, certificate issuer); Docker-specific use cases in `Features/Docker`; the engine
`TimeOps.Docker` gains host scripts (public address, port check, route files) and Docker API calls (container
networks, connect / disconnect). Domains are child rows of `DockerApp`; a lease-guarded `DockerRouteSyncWorker` applies
them, independent of app runs.

**Tech Stack:** .NET 10, EF Core (SQLite + Postgres), YamlDotNet, DnsClient (new NuGet, Infra only), xunit v3, React
(TanStack Router/Query, shadcn on Base UI).

**Spec:** `docs/superpowers/specs/2026-12-05-docker-domains-design.md`

## Global Constraints

- Agents never commit (AGENTS.md "Git"): every "commit" step below is "leave the change in the working tree".
- `TimeOps.Docker` stays dependency-free (no NuGet, no TimeOps project); values reach the host only as base64
  variables of a fixed script, or inside Docker API request bodies; never in a command line.
- No `docker.sock` mount, no Docker label provider in the proxy; no TLS resolver on the catch-all router.
- Every string column has a max-length constant on its entity; migrations added for both providers with the same
  name; `docs/database.md` updated with every table, column and index.
- Domain state never changes an app's `ConfigVersion` / `NeedsApply` / status; app runs never fail because of domains.
- Error codes: constants in a catalog, `DOMAIN_` / `DOCKER_PROXY_` prefixes, documented in `docs/api/docker.md`.
- UTC `DateTime` from `TimeProvider`; no magic strings (constants next to their type).

## Review Focus

- Hostnames in mixed case, with a trailing dot, an IDN (`bücher.de`), a scheme or a port pasted in: normalized or
  refused with a field message, never stored raw (Task 1 tests).
- The same hostname + path saved twice on one host (two apps): 409 `DOMAIN_TAKEN`, also under a race (unique index)
  (Task 6 tests).
- A route file for an app whose target service has no running container (scaled to 0, crashed): the sync marks the
  domain `failed` with a message naming the service, and writes no router pointing nowhere (Task 7 tests).
- Uninstall of an app whose proxy is gone: the uninstall run still succeeds (Task 8 tests).
- A deleted last domain: the app's route file is removed, not left serving (Task 7 tests).

---

### Task 1: `Hostname` value object

**Files:**
- Create: `backend/Src/TimeOps.Domains/Entities/Hostname.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/DomainTest/HostnameTests.cs`

**Interfaces:**
- Produces: `readonly record struct Hostname(string Value)`; `static bool TryParse(string? input, out Hostname host, out string? problem)`;
  `const int MaxLength = 253`; `bool IsSslip`.

- [ ] Tests: `TryParse_MixedCaseTrailingDot_Normalizes` (`Shop.Example.COM.` → `shop.example.com`),
  `TryParse_Idn_ToPunycode` (`bücher.de` → `xn--bcher-kva.de`), `TryParse_SchemePortPathWildcardIp_Refused`
  (`https://a.com`, `a.com:80`, `a.com/x`, `*.a.com`, `1.2.3.4`, `localhost`, 64-char label → false with problem),
  `IsSslip_Detects` (`x.1-2-3-4.sslip.io`).
- [ ] Implement with `IdnMapping.GetAscii`, labels `^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$`, at least two labels, last
  label not all digits.
- [ ] Run `dotnet test --solution TimeOps.slnx --filter-class *HostnameTests` → PASS.

### Task 2: Schema (entities, EF, migrations, docs)

**Files:**
- Create: `backend/Src/TimeOps.Domains/Entities/DockerAppDomain.cs`
- Modify: `DockerApp.cs` (role, domains collection), `DockerHost.cs` (public addresses, route sync lease),
  `Infra/Configurations/DockerConfiguration.cs`, both migration projects (`AddDockerDomains`), `docs/database.md`.

**Interfaces:**
- Produces: `enum DockerAppRole { App, Proxy }`; `DockerApp.Role`, `DockerApp.Domains`, `DockerApp.AddDomain(...)`,
  `UpdateDomain(...)`, `RemoveDomain(Guid)`, `MarkDomainsPending()`, `MarkDomainsInactive()`, `DockerApp.MaxDomains = 20`;
  `DockerAppDomain` (columns per spec "Model"), enums `DomainDnsStatus`, `DomainRouteStatus`, `DomainCertStatus`,
  methods `RecordDns(status, addressesJson, now)`, `RecordRoute(status, error, now)`, `RecordCert(status, notAfter, now)`;
  `DockerHost.PublicIpv4/PublicIpv6`, `SetPublicAddresses(v4, v6)`, `RouteSyncOwner`, `RouteSyncLeaseExpiresAt`.
- Indexes: `docker_application_domains (docker_host_id, hostname, path)` unique; `(workspace_id, hostname)`;
  `(workspace_id, docker_app_id)` (FK); `(route_status)` (worker); `docker_applications (docker_host_id) where role = 'proxy'` unique.

- [ ] Add entities and configuration; domains are an owned collection of the aggregate (`HasMany` + `AutoInclude`,
  like `SecretGroups`).
- [ ] `dotnet ef migrations add AddDockerDomains` for Sqlite and Postgres; inspect both.
- [ ] Extend `WorkspaceDeleteTests` with a domain row; run it on SQLite → PASS.
- [ ] Update `docs/database.md` (ERD, three tables' columns, indexes with their queries).

### Task 3: Runtime-neutral domain services (`Features/DomainNames`)

**Files:**
- Create: `Application/Abstractions/IDnsResolver.cs`, `Application/Features/DomainNames/{DomainDnsChecker,DnsRecordSuggester,SslipDomainFactory,CloudflareRanges,ICertificateIssuer,DomainModels}.cs`,
  `Infra/Domains/DnsClientResolver.cs`, `Infra/Domains/TraefikHttpChallengeIssuer.cs`; add `DnsClient` to `Directory.Packages.props` + Infra csproj.
- Test: `FeatureTests/DomainTest/DomainDnsCheckerTests.cs`, `DnsRecordSuggesterTests.cs`, `SslipDomainFactoryTests.cs`.

**Interfaces:**
- `IDnsResolver.ResolveAsync(string host, IReadOnlyList<string> servers, TimeSpan budget, CancellationToken ct) → DnsAnswer(IReadOnlyList<string> A, IReadOnlyList<string> Aaaa, bool Answered)`
- `IDomainDnsChecker.CheckAsync(Hostname host, PublicAddresses expected, CancellationToken ct) → DnsCheckResult(DomainDnsStatus Status, IReadOnlyList<string> Addresses, string? Hint)`
- `IDnsRecordSuggester.Suggest(IEnumerable<(Hostname Host, DomainDnsStatus Status)>, PublicAddresses) → IReadOnlyList<DnsRecordSuggestion(string Type, string Name, string Value)>`; `ToBind(...) → string`
- `IGeneratedDomainFactory.Create(string appName, string? publicIpv4) → Hostname?` (sslip: `<app>-<6 lowercase alnum>.<a-b-c-d>.sslip.io`)
- `ICertificateIssuer.ResolverFor(DockerAppDomain) → string?` (`letsencrypt` when https and not generated) and `ICertificateProbe` (TODO implementation returns `not_checked`).
- `PublicAddresses(string? Ipv4, string? Ipv6)`.

- [ ] Tests for the checker with a fake resolver: ok, mismatch, missing, proxied (`104.16.0.1`), skipped (sslip),
  stale AAAA without host IPv6 → mismatch with hint, resolver silent → `missing`? no: `not_checked` with hint.
- [ ] Implement; resolver servers from `ISettingsService.GetDomains()` (new settings record `DomainSettings(Resolvers)`,
  default `1.1.1.1`, `8.8.8.8`).
- [ ] Run tests → PASS.

### Task 4: Engine — host scripts and Docker API network calls

**Files:**
- Modify: `TimeOps.Docker/DockerScripts.cs`, `DockerClient.cs` (+ new `DockerClient.Proxy.cs`), `DockerModels.cs`.
- Test: `Tests/TimeOps.Docker.Tests/DockerProxyClientTests.cs`, fakes in `FakeDockerDaemon` / `FakeDockerApi`.

**Interfaces (all on `DockerClient`):**
- `Task<HostAddresses> PublicAddressesAsync(CancellationToken)` — script asks two public echo endpoints (`-4` / `-6`, 5 s each), prints `ipv4=` / `ipv6=`.
- `Task<IReadOnlyList<PortUser>> PortUsersAsync(IReadOnlyList<int> ports, CancellationToken)` — `ss -ltnpH` lines for the ports (or `netstat`), plus containers publishing them (`docker ps --format`); `PortUser(int Port, string Owner)`.
- `Task WriteProxyFileAsync(string project, string fileName, string content, CancellationToken)` / `RemoveProxyFileAsync(...)` — `$HOME/.timeops/docker/<project>/dynamic/<file>`, 600, temp + rename; `fileName` validated `^[a-z0-9-]+\.yaml$`.
- `Task<ContainerNetworks?> InspectNetworksAsync(string container, CancellationToken)` (Docker API `GET /containers/{ref}/json`: state + network names; null = missing).
- `Task ConnectNetworkAsync(string network, string container, CancellationToken)` / `DisconnectNetworkAsync(...)` (`POST /networks/{name}/connect|disconnect`; 403 "already exists" / 404 on disconnect = no-op).

- [ ] Engine tests with `LocalDockerHost` for the file scripts (content byte-for-byte, mode 600, bad file name refused).
- [ ] Implement; extend `FakeDockerDaemon` (operations `pubaddr`, `ports`, `proxyfile`, `proxyrm`; stores files per host) and `FakeDockerApi` (`/networks/*/connect|disconnect`, container inspect with `NetworkSettings.Networks`).
- [ ] Run `TimeOps.Docker.Tests` → PASS.

### Task 5: Proxy (template, locator, service, API)

**Files:**
- Create: `Application/Features/Docker/Templates/timeops-proxy.yaml`, `Features/Docker/IDockerProxyServices.cs` (`IDockerProxyLocator`, `IDockerProxyService`), `Features/Docker/DockerProxy.cs` (constants: project `timeops-proxy`, service `traefik`, dynamic dir, file names), `Infra/Services/Docker/DockerProxyLocator.cs`, `DockerProxyService.cs`; contracts in `Contracts/Docker/DockerProxyContracts.cs`; endpoints in `DockerEndpoints.cs`.
- Modify: `DockerTemplateCatalog` hides `system` templates from `List()`; `DockerAppService` refuses user edits of `role = proxy` apps' template / delete while domains exist (`DOCKER_PROXY_IN_USE`).
- Test: `FeatureTests/DockerTest/DockerProxyTests.cs`.

**Interfaces:**
- `IDockerProxyLocator.GetAsync(Guid workspaceId, Guid hostId, bool live, CancellationToken) → DockerProxyState(DockerProxyStatus Status, Guid? AppId, string? Version, DateTime? CheckedAt, string? ContainerName)`; `DockerProxyStatus { NotInstalled, Running, Stopped, Unhealthy }`.
- `IDockerProxyService`: `GetAsync(ws, hostId)` → `DockerProxyResponse`; `InstallAsync(ws, hostId, InstallDockerProxyRequest(string? AcmeEmail, bool Staging, string? Version), actor)` → creates the system app and starts an apply run (`IDockerAppRunService.StartAsync`); `DetectAddressesAsync(ws, hostId)`; `SetAddressesAsync(ws, hostId, SetDockerHostAddressesRequest(string? Ipv4, string? Ipv6))`.
- Routes: `GET/POST …/docker-hosts/{hostId}/proxy`, `POST …/public-addresses/detect`, `PUT …/public-addresses`.
- Errors: `DOCKER_PROXY_EXISTS`, `DOCKER_PROXY_PORTS_TAKEN`, `DOCKER_PROXY_IN_USE`, `DOCKER_HOST_ADDRESS_INVALID`.

- [ ] Tests: install creates app `timeops-proxy` (role proxy, template inputs), starts apply, second install 409; ports taken → 409 naming owner; addresses detect/set round trip; status `NotInstalled` → `Running` after the apply run.
- [ ] Implement; template: Traefik `v3.6`, ports 80/443/443-udp, `extra_hosts host-gateway`, flags for entrypoints, file provider `/etc/traefik/dynamic`, ping, ACME resolver `letsencrypt` (email input, staging input → `caServer`), `./dynamic` and `./acme` bind mounts; no socket.
- [ ] Run tests → PASS.

### Task 6: Domain use cases and DNS checks

**Files:**
- Create: `Features/Docker/IDockerAppDomainService.cs`, `Features/DomainNames/IDomainCheckService.cs`, `Features/DomainNames/DomainErrors.cs`, validators, `Infra/Services/Docker/DockerAppDomainService.cs`, `Infra/Services/DomainNames/DomainCheckService.cs`, `Contracts/Docker/DockerDomainContracts.cs`, endpoints `DockerAppDomainEndpoints`, `IDockerRouteSyncSignal` (Application/Abstractions) + `InMemoryDockerRouteSyncSignal`.
- Modify: `IDockerAppRepository` (`HostnameTakenAsync`, `ListDomainsWithHostnameAsync`), `AuditActions` (`docker.domain.create|update|delete`).
- Test: `FeatureTests/DockerTest/DockerDomainTests.cs`.

**Interfaces:**
- `IDockerAppDomainService`: `ListAsync(ws, appId)`, `CreateAsync(ws, appId, SaveDockerDomainRequest)`, `UpdateAsync(ws, appId, domainId, SaveDockerDomainRequest)`, `DeleteAsync(ws, appId, domainId)`, `GenerateAsync(ws, appId)`, `SyncAsync(ws, appId)`.
- `SaveDockerDomainRequest(string Hostname, string? Path, bool? StripPath, string Service, int? Port, bool? Https, Guid? RedirectToId)`.
- `DockerDomainResponse(Id, Hostname, Path, StripPath, Service, Port, Https, RedirectToId, Generated, RouteStatus, RouteError, RouteSyncedAt, DnsStatus, DnsAddresses, DnsCheckedAt, CertStatus, CertNotAfter, Warnings)`; list response adds `Proxy` (status) and `PublicIpv4/6`.
- `IDomainCheckService.CheckAppAsync(ws, appId)`, `CheckDomainAsync(ws, appId, domainId)`, `DnsEntriesAsync(ws, appId)` → `DnsEntriesResponse(Records, Bind)`.
- Errors: `DOMAIN_INVALID`, `DOMAIN_TAKEN`, `DOMAIN_SERVICE_UNKNOWN`, `DOMAIN_REDIRECT_INVALID`, `DOMAIN_LIMIT`, `DOMAIN_NOT_FOUND`, `DOMAIN_PROXY_APP` (no domains on the proxy app).

- [ ] Tests: create → `inactive` (not deployed) / `pending` (deployed) and DNS result stored; invalid hostname 400 with field; taken 409; unknown service 400; redirect chain 400; limit 409; generate → sslip HTTP only; delete; workspace warning for the same hostname on another host; check endpoints; dns entries skip sslip and ok rows.
- [ ] Implement (service names come from the app's last `compose config` services? no: from the stored compose YAML parsed with YamlDotNet `services` keys; port default = template connection port when the service matches, else 80).
- [ ] Run tests → PASS.

### Task 7: Route rendering and route sync worker

**Files:**
- Create: `Features/Docker/IProxyRouteRenderer.cs` + `TraefikRouteRenderer.cs` (Application, pure), `Features/Docker/IDockerRouteSync.cs`, `Infra/Services/Docker/DockerRouteSync.cs`, `Api/Workers/DockerRouteSyncWorker.cs`.
- Modify: `IDockerHostRepository` (`TryClaimRouteSyncAsync`, `ReleaseRouteSyncAsync`, `ListHostsWithPendingRoutesAsync` (all workspaces, ids), `IDockerAppRepository.ListRoutedAppsOnHostAsync`.
- Test: `FeatureTests/DockerTest/TraefikRouteRendererTests.cs`, `DockerRouteSyncTests.cs`.

**Interfaces:**
- `IProxyRouteRenderer.RenderApp(string project, IReadOnlyList<ProxyRoute> routes) → string`, `RenderShared() → string`; `ProxyRoute(Hostname Host, string Path, bool StripPath, IReadOnlyList<string> Upstreams, bool Https, string? CertResolver, Hostname? RedirectTo)`.
- `IDockerRouteSync.SyncHostAsync(Guid workspaceId, Guid hostId, CancellationToken)`, `CleanupAppAsync(DockerApp app, DockerClient client, Action<string> log, CancellationToken)`.

- [ ] Renderer tests: one https domain (two routers, redirect middleware ref, `certResolver`), path + strip, redirect domain, generated http-only, hostile hostname impossible (value object) and YAML is parsed back equal.
- [ ] Sync tests (real worker, fakes): deployed app + running proxy → file written in the proxy's `dynamic/`, networks connected, domains `active`; no proxy → `waiting_proxy`; service without container → `failed` with message; last domain deleted → file removed; lease prevents a second concurrent sync.
- [ ] Implement; worker = `BackgroundService`: wakes on `IDockerRouteSyncSignal` or every 30 s; claims hosts by lease (`ExecuteUpdate` CAS, 2 min, owner id).
- [ ] Run tests → PASS.

### Task 8: Hooks in app runs

**Files:** Modify `DockerAppRunExecutionService.cs` (`Record`: apply → `MarkDomainsPending`, uninstall → `MarkDomainsInactive`; proxy app apply → every app of the host pending; before `Down`: `IDockerRouteSync.CleanupAppAsync` best effort with log lines), signal after the run.
- Test: in `DockerRouteSyncTests`: apply marks pending then active; uninstall removes file and disconnects, still succeeds without a proxy.

- [ ] Tests → implement → PASS (SQLite), then the whole Docker test folder on Postgres.

### Task 9: Frontend

**Files:** `frontend/src/@types/api.gen.ts` (regenerated), `frontend/src/lib/docker-domain.ts`, `frontend/src/components/docker/docker-domains-tab.tsx`, `docker-domain-dialog.tsx`, `docker-dns-entries-dialog.tsx`, `docker-proxy-card.tsx`; modify `routes/_app/docker-apps/$appId.tsx` (tab), `routes/_app/docker-hosts/…` (card).

- [ ] Domains tab per spec sketch (Route / DNS / Certificate badges, Sync now, Check all, DNS entries, add / edit / delete, banner when `waiting_proxy`); Proxy card (status, install dialog with email + staging, addresses with Detect). Polls while any domain is `pending`.
- [ ] `pnpm lint && pnpm typecheck && pnpm build` → clean.

### Task 10: Docs and review

- [ ] `docs/api/docker.md` (endpoints, errors), `docs/user-guide/docker-apps.md` (Domains, Proxy), `.claude/rules/docker.md` (proxy, route sync), spec status line, roadmap status.
- [ ] Full `dotnet test` on SQLite and Postgres; `convention-reviewer` subagent; fix findings.
