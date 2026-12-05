# Application health monitoring (background checks, shared health)

Status: built (2026-12-05), phase 1 (cluster applications) and phase 2 (Docker applications). Plan: `docs/superpowers/plans/2026-12-05-app-health-monitoring.md`.

## Goal

Know whether deployed applications are healthy without a page being open. Today a cluster application's health is
computed only while its page polls (`GET …/applications/{id}/resources`, every 5 s) or on Refresh, and nothing keeps it;
the applications list shows no health at all. A background worker re-runs the existing check periodically, every check
(worker, page, Refresh, MCP) feeds one shared health record per application, and the list reads it.

Phase 1: cluster applications, stored in the table `app_health` from the start. Phase 2 (later, same pieces): Docker
applications. Not in scope: history, notifications (a `TODO` marks the place), an admin page for settings.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Reading | The worker calls the **existing** services: cluster → `IAppResourceService.GetTreeAsync`; Docker (phase 2) → `IDockerAppService.RefreshAsync`. No new reading code | One way to compute health; the page and the worker agree |
| Recording | The existing service classifies its own outcome in a **private** method and reports it to the shared `IAppHealthService` | A check counts the same whoever triggered it |
| Model | One shared model for every application kind (`kind` = `cluster_application` \| `docker_application`); state, reason, message, metadata, checked / changed times | Lists, monitoring and later alerts read one shape |
| Storage | Table `app_health` (one row per application, shared by every kind) through `IAppHealthRepository` (scoped); decided 2026-12-05 to skip an in-memory step | Survives restarts, works with several replicas later, no second migration |
| Workers | One per application kind: `ClusterAppHealthWorker` now, `DockerAppHealthWorker` in phase 2 | Different transports, failures and costs |
| Settings | Through `ISettingsService.GetHealthCheck()` (`.claude/rules/backend.md` "Settings"): enabled, interval **300 s**, max parallelism **4**, per-application timeout **30 s** | One place for settings; database later |
| Api | Its own endpoint, neutral to the kind: `GET /workspaces/{ws}/app-health?kind=&appIds=`; existing list responses do not change | Serves both kinds, monitoring and alerts; no impact on existing contracts |
| Push | None: pages read through the Api | Simple; a page already polls its data |
| Notifications | `TODO` in the store's change detection: send per configuration later | Out of scope now |

## Model

`AppHealthReport` (Application) / `AppHealthResponse` (Contracts):

| Field | Meaning |
|---|---|
| `kind` | `cluster_application` \| `docker_application` |
| `workspaceId`, `appId` | The application (the response omits the workspace id) |
| `state` | `healthy` \| `progressing` \| `suspended` \| `degraded` \| `missing` \| `not_deployed` \| `unknown` |
| `reason` | `ok` \| `progressing` \| `suspended` \| `pod_failing` \| `object_failing` \| `object_missing` \| `not_deployed` \| `cluster_unreachable` \| `forbidden` \| `check_failed` |
| `message` | One line for people (the worst object's health message, or the error message); never a secret value |
| `metadata` | Names only: cluster id, namespace, up to 10 failing / missing objects (`Kind/namespace/name: message`) |
| `checkedAt` | When this check ran (UTC) |
| `changedAt` | When `state` last changed (UTC) |

**Bounded fields** (the table's column lengths): max length constants on the entity, one
place applies them (the `AppHealthReport` factory), so no caller can store more and a later database write never fails
on length:

| Field | Limit | How |
|---|---|---|
| `message` | `MessageMaxLength` = 1000 characters | Control characters removed, cut with `…` |
| `metadata` | at most `MaxMetadataObjects` = 10 objects, each `ObjectTextMaxLength` = 300 characters; the whole JSON ≤ `MetadataJsonMaxLength` = 4000 | Each entry cut with `…`; entries dropped from the end until the JSON fits (like `WriteContainers`) |
| `state`, `reason`, `kind` | enums | Stored as their snake_case names (≤ 20, the conversion's column length) |

Cluster classification (private `ReportAsync` in `AppResourceService`, after `GetTreeAsync`):

| Outcome of `GetTreeAsync` | state / reason |
|---|---|
| No inventory (nothing deployed; no cluster call) | `not_deployed` / `not_deployed` |
| Tree `healthy` | `healthy` / `ok` |
| Tree `progressing` / `suspended` | same state / same reason |
| A Pod node (managed or child) is `degraded`, whatever the tree's health (a crash-looping pod under a Deployment that still reports its replicas ready keeps the tree `healthy`) | `degraded` / `pod_failing` |
| Tree `degraded`, otherwise (failed Job, deadline exceeded…) | `degraded` / `object_failing` |
| Tree `missing` with nodes (an applied object is gone) | `missing` / `object_missing` |
| Tree `unknown` (kind not served) | `unknown` / `check_failed` |
| `CLUSTER_UNREACHABLE`, `CLUSTER_KUBECONFIG_UNREADABLE` | `unknown` / `cluster_unreachable` |
| `CLUSTER_RESOURCE_FORBIDDEN` | `unknown` / `forbidden` |
| `APP_NOT_FOUND` | the record is removed |
| `CLUSTER_NOT_FOUND`, anything else | `unknown` / `check_failed` |

The response of `GetTreeAsync` does not change.

## Components

| Piece | Where | What |
|---|---|---|
| `HealthCheckSettings` + `HealthCheckOptions` (`HealthCheck` section, validated at start: interval ≥ 60 s, parallelism 1–16, timeout 5–300 s) | `Application/Features/Settings` | Values and defaults |
| `ISettingsService.GetHealthCheck()` | `Application/Features/Settings`, `Infra/Services/Settings/SettingsService` | Section, else defaults; `TODO: database first` |
| `AppHealthKind`, `AppHealthState`, `AppHealthReason`, `AppHealthReport` | `Application/Features/Health` | Shared model |
| `AppHealthRecord` (entity, table `app_health`) + `AppHealthKind` / `AppHealthState` / `AppHealthReason` | `Domains/Entities` | One row per (workspace, kind, app); `Record(...)` returns whether the state changed, keeps `changedAt` otherwise, counts `consecutiveFailures` |
| `IAppHealthRepository` / `AppHealthRepository` | `Domains/Repositories` / `Infra/Repos` | Find (tracked), list (workspace, kind, ids), `TryAddAsync` (unique violation → false: two checks racing), delete, keys of a kind (all workspaces, worker prune) |
| `IAppHealthService` / `AppHealthService` | `Application/Features/Health` / `Infra/Services/Health` (scoped, by convention) | `ReportAsync(report)` (upsert; on a state change: log names only + `TODO: notifications per configuration`), `RemoveAsync`, `PruneAsync(kind, deployed)`, `ListAsync(workspaceId, request)` (validated, workspace checked). Reporting never fails the caller's check (logged) |
| `AppResourceService` | `Infra/Services/Apps` | + private `ReportAsync` after `GetTreeAsync` (success and failure), classification in `ClusterAppHealth` (Application, pure) |
| `AppService.DeleteAsync` | `Infra/Services/Apps` | Removes the application's row (no FK to the application) |
| `IAppRepository.ListHealthTargetsAsync` | `Domains` / `Infra/Repos` | (workspace id, app id, deployed) of every application, all workspaces; the worker prunes against all, checks the deployed ones (a page's "not deployed" record stays); worker exception (`.claude/rules/backend.md`) |
| `ClusterAppHealthWorker` | `Api/Workers` | Below |
| `AppHealthEndpoints` | `Api/Endpoints` | Below |

### Worker

`ClusterAppHealthWorker` (`BackgroundService`): waits one interval after start (the start stays fast; pages check on
their own meanwhile), then each round: reads `GetHealthCheck()` (off → sleep and read again), lists every application,
prunes records of deleted ones, and calls `GetTreeAsync` for each target in its own DI scope,
`MaxParallelism` at a time, each bounded by the per-application timeout. The service records the result itself. A
failing application is logged (type, ids) and skipped; a failing round never stops the worker. Sleeps `Interval` between
rounds (read every round, so a later database setting applies without restart). `HealthCheck:Enabled = false` in tests.

### Api

`GET /api/v1/workspaces/{ws}/app-health?kind=&appIds=` → `AppHealthResponse[]`, ordered by `appId`. `kind` optional (`cluster_application` \| `docker_application`); `appIds` optional, repeated
(`appIds=…&appIds=…`, at most 200). Errors: 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND`. An application never
checked yet is absent. Operation `GetAppHealth`; docs `docs/api/app-health.md`.

### UI

Applications list: a **Health** column merged by `appId` from `useGetAppHealth("cluster_application", ids of the page)`:
state badge (tones like the tree's), the message as tooltip, "checked 3m ago"; "not checked yet" when absent. The
detail page keeps its live 5-second view.

## Phase 2 (Docker applications, built 2026-12-05)

`DockerAppService.RefreshAsync` and the end of every Docker run report through `DockerAppHealth` (kind
`docker_application`): all containers running → `healthy`; one exited / dead next to running ones, restarting or
unhealthy → `degraded` / `container_failing`; none running → `stopped` / `containers_stopped`; starting / created →
`progressing`; not deployed → `not_deployed`; SSH or docker failures → `unknown` / `host_unreachable`. Metadata carries
`dockerHostId`. The workers share `AppHealthWorker` (loop, prune, parallelism); `DockerHealthCheck` settings (timeout 60 s),
`IDockerAppRepository.ListHealthTargetsAsync`, `DockerAppHealthWorker` with its own settings, and
`.claude/rules/docker.md` drops "never polled by a worker". The Docker apps list may then read `/app-health`.

## Storage

`app_health`: the current state, one row per application (phase 1).

| Column | Type | Notes |
|---|---|---|
| `id` | uuid | PK |
| `workspace_id` | uuid | FK → workspaces, cascade |
| `kind` | string(30) | `cluster_application` \| `docker_application` |
| `app_id` | uuid | Plain column (no FK, like `last_run_id` and the run tables): the id in the table `kind` names |
| `state` | string(20) | |
| `reason` | string(30) | |
| `message` | string(1000), nullable | `AppHealthReport.MessageMaxLength`, already cut by the factory |
| `metadata_json` | string(4000), nullable | Names only; `MetadataJsonMaxLength`, already cut by the factory |
| `checked_at`, `changed_at` | datetime (UTC) | |
| `consecutive_failures` | int | For alerts later (do not alert on one flaky check) |

Indexes: unique `(workspace_id, kind, app_id)`; `(workspace_id, kind, state)` (degraded applications). Without an FK
to the application, deleting an application removes its row in the service (`IAppHealthService.RemoveAsync`), and each
worker round prunes rows of applications no longer deployed; deleting the workspace cascades.

Later, `app_health_events` (history, for "when did it break, for how long" and notifications): `id`, `workspace_id`, `kind`,
`app_id`, `from_state`, `to_state`, `reason`, `message`, `occurred_at`; one row per state change.

## Tests

- Classification: one case per row of the table (stub cluster: healthy, crash-looping pod, failed Job, deleted object,
  unreachable, forbidden, nothing deployed, deleted application).
- Records: `changedAt` moves only on a state change, `consecutiveFailures` counts and resets; two reports racing on a
  new application end with one row; prune; workspace isolation of `ListAsync`; deleting the application or the
  workspace removes the row.
- Limits: a 5000-character message with control characters, 50 failing objects and very long object texts are cut to
  the limits (message ≤ 1000, ≤ 10 objects of ≤ 300, metadata JSON ≤ 4000).
- Worker: one round with the settings on (a fake target list), timeout per application, a failing application does not
  stop the round; off when disabled.
- Endpoint: filters by kind and ids, validation, unknown workspace, an application of another workspace is not listed.
- Settings: defaults, section values, invalid values fail the start.

## Docs updated with the change

`docs/database.md` (table, ERD, indexes), migrations for both providers, `docs/api/app-health.md` (new), `docs/api/applications.md` (the list's health), `.claude/rules/backend.md` (worker
repository exception), `.claude/rules/jobs.md` (the worker), roadmap "Monitoring plan" (step: background checks, shared
health in `app_health`), `docs/ui.md` (Health column), user guide (applications list), `appsettings.Sample.json`
(`HealthCheck` section).
