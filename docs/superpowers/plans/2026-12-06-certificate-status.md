# Certificate status (C1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show, for every HTTPS domain of a Docker app, the certificate the proxy really serves (issued / pending /
failed with reason and hint / staging / expiring), rechecked automatically and on demand, plus a workspace-wide
Domains page.

**Architecture:** A runtime-neutral TLS inspector and classifier in `Features/DomainNames`; a Docker probe that
replaces the `PendingCertificateProbe` registration and reaches `127.0.0.1:443` through the host's existing SSH local
forward; a new worker that only probes. Existing routing, runs and route sync behaviour do not change.

**Tech Stack:** .NET 10 (`SslStream`, `X509Certificate2`), EF Core (SQLite + Postgres), DnsClient (CAA), React +
TanStack Query.

**Spec:** `docs/superpowers/specs/2026-12-06-certificates-design.md` (C1); domains spec
`2026-12-05-docker-domains-design.md`.

## Global Constraints

- **No impact on existing features (user priority):** additive only. Existing code is touched at the points listed
  in "Touch points" below and nowhere else; no existing behaviour, route file, run step or API field changes meaning.
- No private key is ever read; the probe sees only what any TLS client sees.
- The probe never writes route files, never restarts the proxy, never takes a run lock.
- Remote commands: fixed scripts, values as base64 variables (`.claude/rules/docker.md`).
- UTC `DateTime`, max-length constants on every string column, migration for SQLite **and** Postgres.
- No other products' names in repo content.
- Agents never commit.

## Touch points in existing code (the whole list)

| File | Change |
|---|---|
| `Application/Features/DomainNames/IDomainServices.cs` | `ICertificateProbe.ProbeAsync` returns `CertificateObservation` instead of a tuple (same parameters) |
| `Infra/Services/Docker/DockerRouteSync.cs` | the one line calling `RecordCert` passes the observation |
| `Domains/Entities/DockerAppDomain.cs` | `RecordCert` takes the observation fields; three new properties |
| `Infra/Configurations/DockerConfiguration.cs` | three columns |
| `Infra/Extensions/InfraSetup.cs` | registration `PendingCertificateProbe` → `DockerCertificateProbe` (+ inspector) |
| `Infra/Docker/DockerHostSessions.cs` | `DockerSession.ForwardLocalAsync(port, ct)` (new method, nothing else) |
| `Infra/Services/DomainNames/DomainCheckService.cs` (recheck) | probe after the DNS recheck (it already calls the DNS checker) |
| `Contracts/Docker/DockerDomainContracts.cs` | four fields appended to `DockerDomainResponse` |
| `Application/Features/Settings` | three values on `DomainSettings` with defaults |
| Frontend Domains tab, `config/navigation.ts`, proxy dialog | Certificate column; Networking → Domains enabled; CA switch |
| `DockerProxyService.cs`, `DockerEndpoints.cs`, proxy scripts | new method / route / script for the CA switch (C1b); install unchanged |

## Review Focus

1. Proxy not running / host unreachable during a probe → `not_checked` with the reason, never `failed`, never an exception out of the worker.
2. A domain whose route is not active (pending, failed, waiting_proxy, inactive) or HTTPS off is never probed and keeps `cert_status = none` / its last value.
3. A user edit while the worker probes (change token) → the user's change wins; the probe result is dropped.
4. A hostname the proxy has no router for (SNI miss) → `pending`, not `issued` from another domain's certificate.
5. Clock: `pending` → `failed` exactly after the issue timeout measured from `cert_pending_since`, with `FakeTimeProvider`.

---

### Task 1: Inspector and classifier (shared, pure)

**Files:**
- Create: `backend/Src/TimeOps.Application/Features/DomainNames/Certificates.cs` (`CertificateObservation`, `TlsDial`, `ITlsInspector`, `CertificateClassifier`, `CertificateHints`)
- Create: `backend/Src/TimeOps.Infra/DomainNames/TlsInspector.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/DomainTest/CertificateClassifierTests.cs`, `…/DomainTest/TlsInspectorTests.cs` (in-process TLS server, certificates made with `CertificateRequest`)

**Interfaces:**
- Produces:
  - `public delegate Task<Stream> TlsDial(CancellationToken ct);`
  - `public sealed record TlsPeer(string Subject, string Issuer, IReadOnlyList<string> DnsNames, DateTime NotBefore, DateTime NotAfter, bool ChainTrusted);`
  - `public interface ITlsInspector { Task<(TlsPeer? Peer, string? Error)> InspectAsync(TlsDial dial, string hostname, TimeSpan timeout, CancellationToken ct); }`
  - `public sealed record CertificateObservation(DomainCertStatus Status, string? Issuer, DateTime? NotAfter, string? Error);`
  - `public static class CertificateClassifier { public const string ProxyDefaultSubject = "TRAEFIK DEFAULT CERT"; public const string StagingMarker = "(STAGING)"; public static CertificateObservation Classify(string hostname, TlsPeer? peer, string? error, DateTime now); public static bool Covers(IReadOnlyList<string> dnsNames, string hostname); }`
  - `public static class CertificateHints { public static string? For(DomainDnsStatus dns, string? acmeError, bool caaBlocks, bool staging); }`

- [x] **Step 1: Write the failing tests**

`Classify_DefaultCertificate_IsPending`, `Classify_NameNotCovered_IsPending`, `Classify_StagingIssuer_IsStaging`,
`Classify_Expired_IsFailed` (error `"expired"`), `Classify_Valid_IsIssued` (issuer, not-after copied),
`Classify_HandshakeError_IsFailed`, `Covers_Wildcard_MatchesOneLabelOnly` (`*.a.com` covers `x.a.com`, not
`a.com`, not `y.x.a.com`). `InspectAsync_ReadsServedCertificate_BySni` (server picks the certificate by SNI),
`InspectAsync_Timeout_ReturnsError`. Hints: `For_DnsWrong_PointsAtDns`, `For_Unauthorized_PointsAtPort80OrCdn`,
`For_RateLimited`, `For_CaaBlocks`, `For_Staging`.

- [x] **Step 2: Run** `dotnet test --project Tests/TimeOps.IntegrationTests --filter-class "*Certificate*"` → FAIL (types missing)
- [x] **Step 3: Implement.** `TlsInspector`: `SslStream` with `RemoteCertificateValidationCallback` that stores the
  certificate and `SslPolicyErrors` and returns true; `AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = hostname })`;
  DNS names from the SAN extension (`X509SubjectAlternativeNameExtension`). Hint texts are constants in `CertificateHints`.
- [x] **Step 4: Run** → PASS

### Task 2: Columns, entity, settings, migrations

**Files:**
- Modify: `DockerAppDomain.cs`, `DockerConfiguration.cs`, `ISettingsService.cs` / `SettingsService.cs`
- Create: migration `AddDomainCertificateDetails` in `TimeOps.Migrations.Sqlite` and `TimeOps.Migrations.Postgres`
- Modify: `docs/database.md`

**Interfaces:**
- Produces: `DockerAppDomain.CertIssuer` (`CertIssuerMaxLength = 200`), `CertError` (`CertErrorMaxLength = 1000`),
  `CertPendingSince`; `void RecordCert(CertificateObservation observation, DateTime now)` (sets `CertPendingSince`
  when the status turns `Pending`, clears it otherwise; truncates issuer / error to their lengths; keeps the current
  rule `Https ? status : None`).
  `DomainSettings.CertificateIssueTimeout` (10 min), `CertificateRecheckInterval` (24 h), `CertificateWarningDays` (14).

- [x] **Step 1:** entity unit tests `RecordCert_Pending_SetsPendingSinceOnce`, `RecordCert_Issued_ClearsPendingSince`, `RecordCert_HttpsOff_StaysNone`, `RecordCert_LongError_Truncated` → FAIL
- [x] **Step 2:** implement; update the one `RecordCert` call in `DockerRouteSync` and `PendingCertificateProbe`'s return type (still `NotChecked`) so everything compiles
- [x] **Step 3:** add both migrations (`dotnet ef migrations add AddDomainCertificateDetails` per project), update `docs/database.md`
- [x] **Step 4:** run the Docker domain integration class on SQLite → all existing tests still PASS (no behaviour change yet)

### Task 3: Docker probe

**Files:**
- Modify: `Infra/Docker/DockerHostSessions.cs` (`DockerSession.ForwardLocalAsync`)
- Create: `Infra/DomainNames/DockerCertificateProbe.cs`
- Modify: `TimeOps.Docker/DockerScripts.cs`, `DockerClient.Proxy.cs` (`ProxyAcmeErrorAsync`)
- Modify: `Infra/Extensions/InfraSetup.cs` (registration); delete `PendingCertificateProbe.cs`
- Test: `Tests/TimeOps.Docker.Tests/DockerClientProxyTests.cs` (log script with fake `docker logs`), integration fake `FakeCertificateProbe` in `Infrastructure/Fakes/`

**Interfaces:**
- Consumes: `ITlsInspector`, `CertificateClassifier`, `DockerHostSessions`, `IDockerProxyLocator`.
- Produces: `Task<ILocalForward> DockerSession.ForwardLocalAsync(int port, CancellationToken ct)` (loopback only, via
  `IRemoteShell.ForwardLocalAsync(LocalForward.LocalHost, port, ct)`); `Task<string?> DockerClient.ProxyAcmeErrorAsync(string container, string hostname, TimeSpan since, CancellationToken ct)`
  (fixed script, hostname and container as base64 variables, last matching line, ≤ 1000 chars, null when none);
  `DockerCertificateProbe : ICertificateProbe` (one session and one forward per call, every hostname through it;
  unreachable host or stopped proxy → every hostname `NotChecked` with the reason in `Error`).

- [x] **Step 1:** engine tests `ProxyAcmeError_ReturnsLastLineForHost`, `ProxyAcmeError_NoMatch_ReturnsNull`, `ProxyAcmeError_HostnameNeverInCommandLine` → FAIL; implement; PASS
- [x] **Step 2:** register `DockerCertificateProbe`; integration factories replace it with `FakeCertificateProbe` (configurable per hostname) so no test opens a forward
- [x] **Step 3:** run the Docker integration class → PASS

### Task 4: Pending → failed, hints, recheck

**Files:**
- Create: `Application/Features/Docker/IDockerCertificateCheck.cs`, `Infra/Services/Docker/DockerCertificateCheck.cs`
- Modify: `Infra/Services/DomainNames/DomainCheckService.cs` (probe after its DNS recheck), `IDockerAppRepository` (+ `ListHostsWithDueCertificatesAsync`)
- Test: `FeatureTests/DockerTest/DockerCertificateTests.cs`

**Interfaces:**
- Produces: `Task CheckHostAsync(Guid workspaceId, Guid hostId, CancellationToken ct)` — loads the host's HTTPS
  domains with `RouteStatus == Active`, probes them, turns `Pending` older than the issue timeout into `Failed` with
  `ProxyAcmeErrorAsync` as the error, saves through `TrySaveDomainsAsync` (change token). CAA via `IDnsResolver`
  only when a domain turns failed.
  `IDockerAppRepository.ListHostsWithDueCertificatesAsync(DateTime pendingBefore, DateTime checkedBefore, CancellationToken ct)`
  → `(WorkspaceId, HostId)` (all workspaces, ids only; add to the exceptions list in `.claude/rules/backend.md`).

- [x] **Step 1:** tests: `Check_Issued_RecordsIssuerAndExpiry`, `Check_PendingWithinTimeout_StaysPending`,
  `Check_PendingPastTimeout_FailsWithProxyError`, `Check_RouteNotActive_NotProbed`, `Check_HostUnreachable_NotChecked`,
  `Check_UserEditDuringProbe_UserWins`, `Recheck_Domain_ProbesNow` → FAIL
- [x] **Step 2:** implement → PASS

### Task 5: Worker

**Files:**
- Create: `Api/Workers/DockerCertificateWorker.cs` (registered in `Program.cs` next to `DockerRouteSyncWorker`)
- Test: covered by Task 4 service tests + `Worker_DueHosts_Checked` with `FakeTimeProvider`

**Interfaces:**
- Consumes: `IDockerCertificateCheck`, `ListHostsWithDueCertificatesAsync`, `ISettingsService.GetDomains()` (read per round).
- Every 30 s; per host try/catch + log (one host never stops the round); no lease needed (probe is read-only and the
  save is guarded by the change token).

- [x] **Step 1:** test → FAIL; implement; PASS

### Task 6: API

**Files:**
- Modify: `DockerDomainContracts.cs` (+ `CertIssuer`, `CertError`, `CertHint`, `CertCheckedAt` appended), the mapping
- Create: `Contracts/DomainNames/DomainListContracts.cs`, `Application/Features/DomainNames/IDomainListService.cs`, `Infra/Services/DomainNames/DomainListService.cs`, `Api/Endpoints/DomainEndpoints.cs`
- Modify: `docs/api/docker.md`, create `docs/api/domains.md`
- Test: `FeatureTests/DockerTest/DockerCertificateTests.DomainList.cs` (shares the routed-domain helpers)

**Interfaces:**
- Produces: `GET /api/v1/workspaces/{workspaceId}/domains?page&pageSize&search&sortBy&sortDesc&certStatus&expiringWithinDays`
  → `PagedResponse<DomainListItemResponse>`; `DomainListItemResponse(Guid Id, string Hostname, string Runtime, Guid AppId, string AppName, Guid TargetId, string TargetName, bool Https, DomainRouteStatus RouteStatus, DomainDnsStatus DnsStatus, DomainCertStatus CertStatus, string? CertIssuer, DateTime? CertNotAfter, DateTime? CertCheckedAt)`;
  `Runtime` constant `"docker"` now. Operation name `ListDomains`.

- [x] **Step 1:** tests `List_OwnWorkspaceOnly`, `List_FilterExpiring`, `List_FilterCertStatus`, `List_Search_Hostname` → FAIL; implement; PASS
- [x] **Step 2:** `pnpm gen:api` with the Api running

### Task 7: UI

**Files:**
- Modify: `frontend/src/components/docker/docker-domains.tsx` (Certificate column + popover), `src/config/navigation.ts` (Domains enabled)
- Create: `src/routes/_app/domains/index.tsx`, hooks in `src/hooks/api/use-domain.ts`, `src/components/domains/certificate-status.tsx`, labels in `src/lib/domain.ts`, service `src/services/api/domain-service.ts`
- Modify: `docs/ui.md`, `docs/user-guide/docker-apps.md`, `docs/proxy.md` (certificate section)

- [x] **Step 1:** Certificate column: `ToneBadge` issued (success) / pending (spinner, "requesting") / staging (warning) /
  failed (danger) / not checked (muted); "expires in N days" when within `CertificateWarningDays` (warning tone);
  popover: issuer, valid until, last check, error (mono, selectable), hint.
- [x] **Step 2:** Domains page with `ListPage` / `DataListCard`: hostname, app (link to its Domains tab), host, DNS,
  route, certificate, expires; filters in the URL.
- [x] **Step 3:** `pnpm lint && pnpm typecheck && pnpm build`

### Task 7b: Switch the proxy's certificate authority (spec C1b)

**Files:**
- Modify: `TimeOps.Docker/DockerScripts.cs` (`BackupProxyAcme`, exit `ProxyAcmeExit = 96`), `DockerModels.cs` (`DockerFailure.ProxyAcmeUnwritable`), `DockerClient.cs` (message), `DockerClient.Proxy.cs` (`BackupProxyAcmeAsync`)
- Modify: `Contracts/Docker` (`SetDockerProxyCaRequest(bool Staging)`), `IDockerServices.cs` / `DockerProxyService.cs` (`SetCaAsync`), validator, `DockerEndpoints.cs` (`PUT …/proxy/certificate-authority`), `AuditActions.DockerProxyCaChange`
- Frontend: proxy dialog "Certificate authority" row with a Switch to production / staging button (confirm dialog: the proxy restarts, every domain requests a new certificate)
- Test: engine `BackupProxyAcme_MovesFile`, `BackupProxyAcme_NoFile_Ok`, `BackupProxyAcme_NotWritable_Exit96`; integration `SetCa_Same_NoRun`, `SetCa_ToProduction_StartsApplyAndRerenders`, `SetCa_NoProxy_NotFound`

**Interfaces:**
- Produces: `Task<Result<DockerProxyInstallResponse>> SetCaAsync(Guid workspaceId, Guid hostId, SetDockerProxyCaRequest request, string actor, CancellationToken ct)`
  (`RunId` null when unchanged — make it `Guid?` only if it is not already; otherwise return a new `DockerProxyCaResponse(Guid? RunId, DockerProxyResponse Proxy)`).

- [x] **Step 1:** tests → FAIL; implement; PASS

### Task 8: Verification

- [ ] `dotnet test --solution TimeOps.slnx` (SQLite) and `TIMEOPS_TEST_DB_PROVIDER=postgres dotnet test --solution TimeOps.slnx`
- [ ] `convention-reviewer` subagent on the diff
- [ ] Real host: a staging proxy shows `staging`; a domain with port 80 blocked turns `failed` after 10 minutes with
  the proxy's error and the port-80 hint; a good domain shows `issued` with its expiry.

## Deviations while building (2026-12-06)

- `DomainListItemResponse` names the routing target `TargetId` / `TargetName` (not `HostId` / `HostName`: `hostName`
  collides with `hostname` in camelCase JSON). It also carries `Path`, `Generated`, `CertError` and `CertHint`.
- Domain list tests live in a partial of `DockerCertificateTests` to reuse its routed-domain setup.
- `SetCaAsync` returns `DockerProxyCaResponse(Guid? RunId, DockerProxyResponse Proxy)`; it refuses with
  `DOCKER_APP_HOST_BUSY` before touching the host when a run is active, and answers `DOCKER_PROXY_NOT_INSTALLED` (404)
  / `DOCKER_PROXY_ACME_UNWRITABLE` (409). The audit entry details hold `ca: staging | production`.
- CAA problems are recognised in the CA's error text only (no CAA lookup); the spec says so.
- The Docker tab's "Check DNS" button became "Recheck" (DNS and certificates).
