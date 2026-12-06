# Runs API

Provisioning runs apply a YAML **profile** (a template, a workspace profile or edited YAML; `docs/api/profiles.md`) to one server over SSH. Design:
`docs/superpowers/specs/2026-11-09-provisioning-runs-design.md`. Profiles: `backend/Src/TimeOps.Provisioning/Data/Profiles/`.
Every route needs a session; enums are snake_case strings.

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| POST | `/api/v1/workspaces/{ws}/servers/{serverId}/runs` | `StartRunRequest { yaml, inputs, checkMode, profileId?, template? }` → `RunResponse` (queued). `yaml` is what runs (≤ 64000 chars); `profileId`/`template` only record its origin | 400 `VALIDATION_FAILED`, 400 `PROFILE_INVALID` (`details["yaml"]`), 400 `RUN_INPUT_INVALID` (`details["inputs.<name>"]`), 400 `RUN_UNSUPPORTED_SERVER`, 404 `SERVER_NOT_FOUND`, 404 `PROFILE_NOT_FOUND` (profileId of another workspace), 404 `PROFILE_TEMPLATE_NOT_FOUND`, 409 `RUN_SERVER_BUSY` / `RUN_CLUSTER_BUSY` (the server is a node of a cluster with an active application run) / `RUN_DOCKER_BUSY` (the server is a Docker host with an active Docker application run) |
| GET | `/api/v1/workspaces/{ws}/runs?page=&pageSize=&status=&checkMode=&search=` | `PagedResponse<RunResponse> { items, total, page, pageSize }`, newest first. `page` 1–100000 (default 1), `pageSize` 1–100 (default 25), `status` a run status (`failed`; case-insensitive), `checkMode` `true` = plans / `false` = applies, `search` (≤ 200) matches the profile or server name, case-insensitively (ASCII-only on SQLite), `sortBy` a field of `RunResponse` (`queuedAt`, `profile`, `serverName`, `status`, …; sorted by that entity property; **no allowlist: an unknown field is a 500**; without it: newest first), `sortDesc` (default false when `sortBy` is given) | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/runs/{runId}` | 204; deletes the run with its steps, log chunks and YAML snapshot. Nothing changes on the server | 404 `RUN_NOT_FOUND`, 409 `RUN_ACTIVE` (queued or running: cancel it first) |
| POST | `/api/v1/workspaces/{ws}/runs/delete` | `DeleteRunsRequest { ids }` (1–100, duplicates ignored) → 204. **All or none**: one unknown or active run deletes nothing | 400 `VALIDATION_FAILED`, 404 `RUN_NOT_FOUND`, 409 `RUN_ACTIVE` (the first one found) |
| GET | `/api/v1/workspaces/{ws}/runs/{runId}` | `RunDetailResponse { run, steps, profileYaml }` (`profileYaml`: the exact YAML run, always present) | 404 `RUN_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/runs/{runId}/logs?afterSeq=` | stored `RunLogLine { seq, stepId, text }[]` after `afterSeq` | 404 `RUN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/runs/{runId}/cancel` | `RunResponse` (queued → cancelled at once; running → the **current command is stopped** and the run ends `cancelled`, its step `failed` "Cancelled by a user") | 404 `RUN_NOT_FOUND`, 409 `RUN_NOT_CANCELLABLE` |

- `checkMode: true` = **plan**: only reads run (shell `check`, module read phases); steps that would change are
  `changed` (as in a check-mode dry run; `ok` with `changedWhen: false`) with `would change: <diff>` for modules (e.g. `would change: install: ufw`, `would change: create
  /tmp/timeops-hello`) or "would change (plan)" for shell steps; steps that cannot be predicted are `skipped` with "would run (plan)".
  So a plan's `countChanged` is "would change" and `countSkipped` is "would run"; the UI labels them that way.
  On apply, a changed module step's `message` is its diff. A step with `changedWhen: false` reports `ok`.
- A step with `retries` logs `retrying (n/N) in Ns: <reason>` between attempts (apply only).
- `status`: `queued` → `running` → `succeeded` | `failed` | `cancelled` | `interrupted` (TimeOps stopped or its process died
  mid-run; never re-run automatically).
- Step `status`: `running` | `ok` (already in the desired state) | `changed` | `failed` | `skipped`.
- Sensitive inputs are shown as `****` in `inputs` and never stored; sensitive outputs (e.g. a k3s node token) never
  appear in logs. Scripts reach the server on **stdin** (into a private temp file), never on the command line.
- Inputs: at most 32, names ≤ 64 and values ≤ 4000 characters, all together ≤ 8000 (400 `VALIDATION_FAILED`).
- Every step gets `TIMEOPS_SSH_PORT` (the port TimeOps connects to); `base` keeps it open in the firewall by default.
- A run whose process died is marked `interrupted` by the worker's periodic lease sweep (its open step `failed`).

## Live logs (SignalR `/hubs/runs`)

1. Load the run (`GET …/runs/{id}`) and its stored lines (`GET …/logs?afterSeq=0`); remember the last `seq`.
2. Connect to `/hubs/runs` (session cookie), listen, invoke `Subscribe(workspaceId, runId, afterSeq)` (returns lines not
   yet stored), **then** load stored lines and the run over REST: subscribing first leaves no gap. The hub pushes
   `RunLog(runId, line)` (in sequence order), `RunStep(runId, step)`, `RunStatus(runId, run)`.
3. Keep lines by `seq` (deduplicate, sort). On reconnect, repeat 2.
