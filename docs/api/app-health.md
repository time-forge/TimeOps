# Application health API

The current health of the workspace's applications, any kind, as the last check left it (spec
`docs/superpowers/specs/2026-12-05-app-health-monitoring-design.md`). Every check records it. Cluster applications: the
background worker (`HealthCheck`, default every 5 minutes), the application page (`GET …/applications/{id}/resources`),
Refresh and MCP. Docker applications: the background worker (`DockerHealthCheck`, default every 5 minutes, calling
Refresh), `POST …/docker-apps/{id}/refresh` and the end of every run. Stored in `app_health` (`docs/database.md`). Needs a session (`docs/api/auth.md`).

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/app-health?kind=&appIds=` | `AppHealthResponse[]` ordered by `appId`. `kind` optional: `cluster_application` \| `docker_application`; `appIds` optional, repeated (`appIds=…&appIds=…`, at most 200). An application never checked yet is absent | 400 `VALIDATION_FAILED` (unknown kind, too many ids), 404 `WORKSPACE_NOT_FOUND` |

## Bodies

- `AppHealthResponse { kind, appId, state, reason, message, metadata, checkedAt, changedAt, consecutiveFailures }`:
  - `state`: `healthy` \| `progressing` \| `suspended` \| `degraded` \| `missing` \| `not_deployed` \| `stopped` (Docker:
    deployed, no container runs) \| `unknown`.
  - `reason`: `ok` \| `progressing` \| `suspended` \| `pod_failing` (a pod crash-loops, cannot pull its image, failed…,
    even when its Deployment still reports ready replicas) \| `object_failing` (a failed Job, a deadline exceeded…)
    \| `object_missing` (an applied object is gone) \| `not_deployed` \| `cluster_unreachable` (the cluster's API does
    not answer or its kubeconfig cannot be read) \| `forbidden` \| `check_failed`; Docker: `container_failing` (a container exited or died next to
    running ones, restarts, or fails its health check) \| `containers_stopped` \| `host_unreachable` (SSH or docker on the
    host failed).
  - `message`: one line for people (≤ 1000 characters), e.g. `Pod/web-1-x: CrashLoopBackOff`, or the error.
  - `metadata`: `{ clusterId, namespace, objects, dockerHostId }`, names only, at most 10 failing / missing objects
    (`Kind/namespace/name: message`, or `service (container): state, status`).
  - `changedAt`: when `state` last changed; `consecutiveFailures`: checks in a row that were degraded, missing, stopped or unknown.

## Settings

`HealthCheck` section, read through `ISettingsService` (defaults when absent; invalid values stop the start):
`Enabled` (true), `IntervalSeconds` (300, ≥ 60), `MaxParallelism` (4, 1–16), `AppTimeoutSeconds` (30, 5–300).
`DockerHealthCheck` section, same fields, `AppTimeoutSeconds` 60 by default (SSH).
