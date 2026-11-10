# Runs API

Provisioning runs apply a built-in YAML **profile** to one server over SSH. Design:
`docs/superpowers/specs/2026-11-09-provisioning-runs-design.md`. Profiles: `backend/Src/TimeOps.Provisioning/Data/Profiles/`.
Every route needs a session; enums are snake_case strings.

## Endpoints

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/profiles` | `ProfileResponse[]` (name, description, supportedOs/Arch, inputs, step names) | |
| POST | `/api/v1/workspaces/{ws}/servers/{serverId}/runs` | `StartRunRequest { profile, inputs, checkMode }` → `RunResponse` (queued) | 400 `RUN_INPUT_INVALID` (`details["inputs.<name>"]`), 400 `RUN_UNSUPPORTED_SERVER`, 404 `SERVER_NOT_FOUND`, 404 `RUN_PROFILE_NOT_FOUND`, 409 `RUN_SERVER_BUSY` |
| GET | `/api/v1/workspaces/{ws}/runs` | latest 100 `RunResponse`, newest first | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/runs/{runId}` | `RunDetailResponse { run, steps }` | 404 `RUN_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/runs/{runId}/logs?afterSeq=` | stored `RunLogLine { seq, stepId, text }[]` after `afterSeq` | 404 `RUN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/runs/{runId}/cancel` | `RunResponse` (queued → cancelled at once; running → the **current command is stopped** and the run ends `cancelled`, its step `failed` "Cancelled by a user") | 404 `RUN_NOT_FOUND`, 409 `RUN_NOT_CANCELLABLE` |

- `checkMode: true` = **plan**: only `check` commands run; steps that would change are `skipped` with "would change (plan)".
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
