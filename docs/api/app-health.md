# Application health API

The current health of the workspace's applications, any kind, as the last check left it (spec
`docs/superpowers/specs/2026-12-05-app-health-monitoring-design.md`). Every check records it: the background worker
(every `HealthCheck:IntervalSeconds`, default 5 minutes), the application page (`GET …/applications/{id}/resources`),
Refresh and MCP. Stored in `app_health` (`docs/database.md`). Needs a session (`docs/api/auth.md`).

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/app-health?kind=&appIds=` | `AppHealthResponse[]` ordered by `appId`. `kind` optional: `cluster_application` \| `docker_application` (Docker applications are not checked yet); `appIds` optional, repeated (`appIds=…&appIds=…`, at most 200). An application never checked yet is absent | 400 `VALIDATION_FAILED` (unknown kind, too many ids), 404 `WORKSPACE_NOT_FOUND` |

## Bodies

- `AppHealthResponse { kind, appId, state, reason, message, metadata, checkedAt, changedAt, consecutiveFailures }`:
  - `state`: `healthy` \| `progressing` \| `suspended` \| `degraded` \| `missing` \| `not_deployed` \| `unknown`.
  - `reason`: `ok` \| `progressing` \| `suspended` \| `pod_failing` (a pod crash-loops, cannot pull its image, failed…,
    even when its Deployment still reports ready replicas) \| `object_failing` (a failed Job, a deadline exceeded…)
    \| `object_missing` (an applied object is gone) \| `not_deployed` \| `cluster_unreachable` (the cluster's API does
    not answer or its kubeconfig cannot be read) \| `forbidden` \| `check_failed`.
  - `message`: one line for people (≤ 1000 characters), e.g. `Pod/web-1-x: CrashLoopBackOff`, or the error.
  - `metadata`: `{ clusterId, namespace, objects }`, names only, at most 10 failing / missing objects
    (`Kind/namespace/name: message`).
  - `changedAt`: when `state` last changed; `consecutiveFailures`: checks in a row that were degraded, missing or unknown.

## Settings

`HealthCheck` section, read through `ISettingsService` (defaults when absent; invalid values stop the start):
`Enabled` (true), `IntervalSeconds` (300, ≥ 60), `MaxParallelism` (4, 1–16), `AppTimeoutSeconds` (30, 5–300).
