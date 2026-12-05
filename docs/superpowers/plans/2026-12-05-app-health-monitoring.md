# Application health monitoring (plan)

Status: **approved** (2026-12-05); spec: `docs/superpowers/specs/2026-12-05-app-health-monitoring-design.md` (the spec
wins where they differ).
Rules: AGENTS.md (agents never commit), no new table in this round.

## Decisions so far

- A background worker checks deployed applications periodically instead of relying on the UI's 5-second poll or the
  Refresh button. **Cluster applications first**; Docker applications later with the same pieces.
- The worker **calls the existing services again**, no new reading code: cluster → `IAppResourceService.GetTreeAsync`;
  Docker (later) → `IDockerAppService.RefreshAsync`.
- The existing services get one change: after their work, a **private** method classifies the outcome (healthy,
  progressing, pod failing, object missing, cluster unreachable, forbidden, not deployed…) and passes it to **one public
  shared service** that keeps it. So a check counts the same whether the worker, the UI or Refresh triggered it.
- The shared service is reused by every application kind: it records the **kind** (cluster application, Docker
  application), ids, state, reason, message, metadata (cluster / host, failing objects), checked / changed times.
  Stored in the table `app_health` from phase 1 (decided 2026-12-05, no in-memory step); a `TODO` marks where
  notifications will be sent later, according to configuration.
- All settings of this round go through **`ISettingsService`** (the existing settings service, extended; no new
  service). It reads `appsettings` sections or defaults kept in it for now (today's hard-coded values move into it);
  later it reads the database (admin-editable, validated, audited) without changing callers. Rule recorded in AGENTS.md
  and `.claude/rules/backend.md` "Settings". Host config (database, master key, URLs, auth) is not a setting.
- Defaults: every **5 minutes**, at most **4** applications checked at a time (from `ISettingsService`; the detail page
  keeps its live 5-second view while open).
- No SignalR push: the UI reads the stored health through the Api as it does today.
- One shared health model for every application kind (`kind` = `cluster_application` | `docker_application`); stored in
  memory now, one shared table (with a `kind` column) if it moves to the database later.
- Health is read through **its own endpoint, neutral to the application kind**: `GET /workspaces/{ws}/app-health
  ?kind=&appIds=` → `[{ kind, appId, state, reason, message, checkedAt, changedAt }]`. Existing list responses
  (applications, Docker apps) do not change; the list pages call it and merge by `appId`. Not `/health` (confused with
  `/healthz`).
- Cluster and Docker checks are separate workers (different transports, intervals and failures); they share the health
  service, the health model and the config service.

## Phase 1: cluster applications

| File | Create / update | What |
|---|---|---|
| `Application/Features/Settings/ISettingsService.cs` | update | Add `HealthCheckSettings GetHealthCheck()` (enabled, interval 300 s, max parallelism 4, per-app timeout) |
| `Application/Features/Settings/HealthCheckSettings.cs` | create | Record of the health check settings + defaults as constants; options class for the `HealthCheck` section |
| `Infra/Services/Settings/SettingsService.cs` | update | `GetHealthCheck()`: the `HealthCheck` section, else the defaults; `TODO: read from the database first` |
| `Application/Features/Health/AppHealthModels.cs` | create | `AppKind` (`ClusterApplication`, `DockerApplication`), `AppHealthState` (healthy, progressing, degraded, missing, unknown, not deployed), `AppHealthReason` (ok, pod failing, object missing, cluster unreachable, forbidden, …), `AppHealthReport` (kind, workspace id, app id, state, reason, message, metadata, checked at) |
| `Application/Features/Health/IAppHealthService.cs` | create | Public shared service: `ReportAsync(AppHealthReport)`, `Find(kind, appId)`, `List(workspaceId, kind)` |
| `Application/Abstractions/IAppHealthStore.cs` + `Infra/.../InMemoryAppHealthStore.cs` | create | Singleton, in memory: last report per (kind, app); detects a state change; `TODO: send notifications per configuration`; prune |
| `Infra/Services/Health/AppHealthService.cs` | create | Scoped: report / remove / list (validated, workspace-scoped) over the store |
| `Infra/Services/Apps/AppResourceService.cs` | update | After `GetTreeAsync` (success or failure), a private `ReportAsync` maps the tree / error to an `AppHealthReport` and calls `IAppHealthService` |
| `Domains/Repositories/IAppRepository.cs` + `Infra/Repos/AppRepository.cs` | update | `ListHealthTargetsAsync`: (workspace id, app id, deployed) of every application, all workspaces (worker exception, like `ListMonitoringTargetsAsync`) |
| `Api/Workers/ClusterAppHealthWorker.cs` | create | Every interval (from the config service): lists the targets, calls `GetTreeAsync` per app in its own scope, limited parallelism; a failed round never stops the worker |
| `Infra/Extensions/InfraSetup.cs`, `Api/Program.cs` | update | Register the config service, the health service (singleton) and the worker |
| `Api/appsettings.Sample.json` | update | `HealthCheck` section with the defaults (optional values) |
| `Contracts/Health/AppHealthContracts.cs` | create | `AppHealthResponse` (kind, app id, state, reason, message, checked at, changed at), `AppHealthListRequest` (kind?, app ids?) |
| `Api/Endpoints/AppHealthEndpoints.cs` | create | `GET /workspaces/{ws}/app-health?kind=&appIds=` → `IAppHealthService.List…` (workspace-scoped; empty before the first check) |
| Frontend: `services/api` + `hooks/api` + applications list | create / update | `appHealthService` / `useGetAppHealth(kind, appIds)`; Health column + "checked Xs ago" merged by `appId` |
| Tests | create | Classification per case (healthy, pod failing, missing, unreachable, forbidden, not deployed), health service change detection, worker round with a fake service, config defaults |
| Docs | update | `docs/api/app-health.md` (new), `docs/api/applications.md`, `.claude/rules/backend.md` (worker repository exception), `.claude/rules/jobs.md` (the worker), AGENTS.md "Decisions" (stored health, background checks), roadmap "Monitoring plan" |

## Phase 2: Docker applications (built 2026-12-05)

| File | Create / update | What |
|---|---|---|
| `Infra/Services/Docker/DockerAppService.cs` | update | After `RefreshAsync`, a private `ReportAsync` maps the containers / error to an `AppHealthReport` (kind `DockerApplication`) |
| `IDockerAppRepository` + repo | update | `ListHealthTargetsAsync` (all workspaces) |
| `Api/Workers/DockerAppHealthWorker.cs` | create | Calls `RefreshAsync` per deployed app on its own interval (config service) |
| `ISettingsService` | update | Docker health check settings |
| `.claude/rules/docker.md` | update | Replace "never polled by a worker" with the new rule |
| Frontend: Docker apps list | update (optional) | Read state from `/app-health?kind=docker_application`; the list response's container-derived state stays meanwhile |

## Later (not in this round)

- Store health in the database (table or columns) and keep a history of changes.
- Notifications (email, webhook, Slack) on state changes, per configuration.
- Settings stored in the database behind `ISettingsService` (admin page, validation, audit `settings.update`).
- Move the existing options (`MonitoringOptions`, `TerminalOptions`, `ProvisioningOptions`, `SourcesOptions`,
  `HelmOptions`, `McpOptions`) behind `ISettingsService`.

## Open questions

None (all answered 2026-12-05).
