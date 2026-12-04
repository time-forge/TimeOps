# Docker API

**Docker hosts** are servers running Docker; **Docker applications** (C# `DockerApp`) are Docker Compose projects
TimeOps deploys to them over SSH, with no agent on the server. All routes are workspace-scoped and need a session
(`docs/api/auth.md`). Design: `docs/superpowers/specs/2026-12-04-docker-target-design.md`. Types: `pnpm gen:api`.
Enums are snake_case strings.

## Docker hosts

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-hosts` | `DockerHostResponse[]` by name | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-hosts/{id}` | `DockerHostResponse` | 404 `DOCKER_HOST_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts` | `CreateDockerHostRequest { serverId, name? }` (empty name = the server's) → `DockerHostResponse`. Checks Docker once over SSH; a failed check (no Docker, no daemon access, SSH down) is recorded in `checkError`, not an error | 400 `VALIDATION_FAILED`, 404 `SERVER_NOT_FOUND`, 409 `DOCKER_HOST_SERVER_TAKEN` (one host per server) / `DOCKER_HOST_NAME_TAKEN` |
| POST | `/api/v1/workspaces/{ws}/docker-hosts/{id}/check` | → `DockerHostResponse` with `dockerVersion`, `composeVersion`, `usesSudo`, `checkedAt`, `checkError` | 404 `DOCKER_HOST_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/docker-hosts/{id}` | 204; the server and what runs on it stay | 404 `DOCKER_HOST_NOT_FOUND`, 409 `DOCKER_HOST_HAS_APPLICATIONS` |

Deleting a server that is a Docker host answers 409 `SERVER_HAS_DOCKER_HOST` (`docs/api/servers.md`); starting a
provisioning run on it while a Docker application run is active answers 409 `RUN_DOCKER_BUSY`.

## Docker applications

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/docker-apps?page=&pageSize=&dockerHostId=&search=&sortBy=&sortDesc=` | `PagedResponse<DockerAppSummaryResponse>`; `search` matches the name; `sortBy` a field of the summary (`name` default) | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-apps/{id}` | `DockerAppResponse` (compose file decrypted; `composeUnreadable` when the keys changed) | 404 `DOCKER_APP_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-apps` | `CreateDockerAppRequest { dockerHostId, name, compose, timeoutSeconds? }` → `DockerAppResponse` | 400 `VALIDATION_FAILED` (name not a DNS label; compose empty, > 64,000 bytes, not YAML, or without a `services` mapping), 404 `DOCKER_HOST_NOT_FOUND`, 409 `DOCKER_APP_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/docker-apps/{id}` | `UpdateDockerAppRequest { compose, timeoutSeconds? }` → `DockerAppResponse`; takes effect on the next run | 400 `VALIDATION_FAILED`, 404 `DOCKER_APP_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-apps/{id}/refresh` | → `DockerAppResponse`: reads the project's containers on the host now (`compose ps --all` over SSH) and stores them | 404 `DOCKER_APP_NOT_FOUND` / `DOCKER_HOST_NOT_FOUND`, 502 `DOCKER_HOST_UNREACHABLE` |
| DELETE | `/api/v1/workspaces/{ws}/docker-apps/{id}?forget=` | 204. Allowed when not deployed; deployed only with `forget=true` (removes it from TimeOps, leaves the containers). Run history stays | 404 `DOCKER_APP_NOT_FOUND`, 409 `DOCKER_APP_DEPLOYED` / `DOCKER_APP_RUN_ACTIVE` |

`compose` is stored only as ciphertext (purpose `docker-compose`), never logged; it reaches the host base64-encoded
inside the run's script and is written to `~/.timeops/docker/<name>/compose.yaml` (mode 600). Relative paths and
bind mounts in it resolve in that directory.

## Runs

| Method | Route | Body → success | Errors |
|---|---|---|---|
| POST | `/api/v1/workspaces/{ws}/docker-apps/{id}/runs` | `StartDockerAppRunRequest { mode: plan \| apply \| uninstall, fromRunId? }` → `DockerAppRunResponse` (queued). `fromRunId` runs that run's compose file again | 400 `VALIDATION_FAILED` / `DOCKER_APP_NOTHING_TO_UNINSTALL` / `DOCKER_APP_RUN_OTHER_APPLICATION`, 404 `DOCKER_APP_NOT_FOUND` / `DOCKER_HOST_NOT_FOUND` / `DOCKER_APP_RUN_NOT_FOUND`, 409 `DOCKER_APP_HOST_BUSY` (one active run per host) / `DOCKER_APP_SERVER_BUSY` (a provisioning run on the host's server) |
| GET | `/api/v1/workspaces/{ws}/docker-app-runs?page=&pageSize=&appId=&status=&mode=&sortBy=&sortDesc=` | `PagedResponse<DockerAppRunResponse>`, newest first | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-app-runs/{id}` | `DockerAppRunDetailResponse { run, steps, changes, containers, compose }`; `changes`: `{ kind: container \| network \| volume \| image, name, service, action: unchanged \| start \| pull \| create \| recreate \| remove }` from `compose up --dry-run` (plan and apply; empty for uninstall) | 404 `DOCKER_APP_RUN_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/docker-app-runs/{id}/logs?afterSeq=` | `RunLogLine[]` stored after `afterSeq` | 404 `DOCKER_APP_RUN_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/docker-app-runs/{id}/cancel` | `DockerAppRunResponse`; a running run stops its current docker command | 404 `DOCKER_APP_RUN_NOT_FOUND`, 409 `DOCKER_APP_RUN_NOT_CANCELLABLE` |

Steps: plan = Connect → Check Docker → Validate (`compose config`: services and images only) → Plan changes
(`compose up --dry-run`: what an apply would create, recreate, start or remove; nothing changes on the host) → Status;
apply = Connect → Check Docker → Validate → Plan changes → Write compose file → Pull images → Start services
(`up -d --remove-orphans --wait`) → Status. "Apply this plan" = `{ mode: apply, fromRunId: <plan run> }`; uninstall = Connect → Check Docker → Stop services (`down --remove-orphans`, volumes kept) → Status. Validate
and uninstall refuse a project of the same name started from another file ("TimeOps does not take over projects it
did not start").

Live log: `/hubs/runs`, `SubscribeDocker(workspaceId, runId, afterSeq)`; lines `RunLog`, steps `RunStep`, status
`DockerAppRunStatus` (same rules as application runs, `docs/api/applications.md`).
