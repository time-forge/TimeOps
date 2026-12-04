# Docker target (Docker hosts, Docker applications, runs)

Status: phase 1 being built (2026-12-04). Roadmap section 4.1.

## Goal

Deploy a Docker Compose application to a server that runs Docker, agentless, with the same run model as Kubernetes
applications: plan / apply / uninstall runs with a lease, steps, live logs and history.

Compared with Coolify (studied 2026-12-04, `coolify-main`): Coolify calls the `docker` CLI over the system `ssh` binary
(ControlMaster), uploads files as base64 inside commands, builds in a helper container on the server and keeps an agent
(Sentinel) on every server that pushes container state back. TimeOps keeps the CLI-over-SSH idea and drops the rest:
SSH.NET with pinned host keys, values only through base64-encoded variables in a fixed script, no helper container, no
agent (AGENTS.md "Agentless").

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Tables | **Separate** from Kubernetes applications: `docker_hosts`, `docker_applications`, `docker_application_runs`, `docker_application_run_logs` (phase 1); `docker_app_secret_groups` (phase 2) | About half of `applications`' columns are Kubernetes-only; a Docker application has a different life cycle (no inventory of objects, no chart); the working Kubernetes code is not touched. Same precedent as `provision_runs` / `application_runs` |
| Target | `docker_hosts` (C# `DockerHost`): a server + `kind` (`standalone`; `swarm` later) | The counterpart of `clusters`: scopes and placement rules (phase 2) point to it; Swarm only adds a kind |
| Engine | New project `TimeOps.Docker`: no other TimeOps project, no EF, no ASP.NET | Same boundary as `TimeOps.Kubernetes`; reached through its own shell port (`IDockerShell`) that Infra implements with the server's SSH session |
| Transport | `docker` CLI over SSH (SSH.NET, pinned host key) | No Docker API to expose (TCP has no auth); no agent |
| Commands | One fixed POSIX script per operation; values (project name, directory, compose file) are base64-encoded variable assignments at the top of the script; the script travels on stdin into a private temp file (`ProvisionEngine`'s runner); the command line holds no value | `.claude/rules/provisioning.md` "Remote commands" |
| Privileges | The script uses `docker` when the login user can reach the daemon, else `sudo -n docker`; neither = a clear failure naming the `docker` group | Root not required; no password prompt |
| Files | `$HOME/.timeops/docker/<project>/compose.yaml` (mode 600, written to a temp file then renamed). Uninstall runs `compose down` and keeps the directory (relative bind mounts hold data) and the volumes | Never delete user data |
| Project | Compose project name = the application's name (DNS label, ≤ 63), unique per Docker host | `docker compose ls` shows the user's name |
| Ownership | Apply refuses a compose project of that name whose config file is not TimeOps' file (`compose ls --all`) | Never take over a project started by hand |
| State | Pulled on demand over SSH (`compose ps --all --format json`): after every run (stored on the run and the application) and by "Refresh" on the detail page. No polling worker in phase 1 | Agentless; nothing runs when nobody looks |
| Source | Phase 1: compose YAML pasted in TimeOps, ≤ 64,000 UTF-8 bytes, stored as `ISecretProtector` ciphertext (purpose `docker-compose`) on the application and copied onto each run | Same rule as Kubernetes YAML; it may hold passwords until secrets come |
| Locks | One active run per Docker host (filtered unique index); a provisioning run on the host's server blocks a Docker run and the reverse | `.claude/rules/jobs.md` |

## Phases

1. **This change.** Docker hosts (create from a server, check Docker, delete), Docker applications (compose YAML,
   create / edit / delete), runs (plan, apply, uninstall; cancel; logs live and stored), containers (after each run and
   on refresh). Api, worker, UI pages, docs.
2. Workspace secrets: `docs/superpowers/specs/2026-12-04-docker-secrets-design.md` (2a: references, attached groups,
   `.timeops.env`, records; 2b: Docker host scopes, save and apply, "used by" lists). Then environments (placement rules
   gain a Docker host), Git source (compose file path in a connected repository), MCP tools.
3. Images from Releases (build → push → deploy), Swarm (`kind = swarm`, `docker stack deploy`), container logs and
   restart actions.

## Model (phase 1)

`docker_hosts`

| Column | Notes |
|---|---|
| `id`, `workspace_id`, audit columns | `AggregateRoot` |
| `name` | ≤ 100, unique per workspace |
| `server_id` | composite FK `(workspace_id, server_id)` → servers, cascade (service check: a server with a Docker host cannot be deleted, `SERVER_HAS_DOCKER_HOST`); unique per workspace (one standalone host per server) |
| `kind` | `standalone` |
| `docker_version`, `compose_version` | ≤ 100, from the last check |
| `checked_at`, `check_error` | last check; error ≤ 1000 |

`docker_applications`

| Column | Notes |
|---|---|
| `id`, `workspace_id`, audit columns | |
| `docker_host_id` | composite FK, cascade (service check: `DOCKER_HOST_HAS_APPLICATIONS`) |
| `name` | DNS label ≤ 63 = compose project; unique per host |
| `compose_ciphertext` | ≤ 90,000 |
| `timeout_seconds` | 30..3600, default 300 (`up --wait-timeout`) |
| `revision`, `last_applied_at`, `last_run_id` | revision increments on each successful apply |
| `deployed` | true after a successful apply, false after a successful uninstall |
| `containers_json`, `containers_at` | last known containers (≤ 32,000) |

`docker_application_runs`: `workspace_id`, `app_id` (no FK: history survives), `docker_host_id` (lock scope), `app_name`,
`mode` (`plan` / `apply` / `uninstall`), `compose_ciphertext` (snapshot), `status`, `triggered_by`, `owner_id`,
`lease_expires_at`, `queued_at` / `started_at` / `finished_at`, `revision`, `error_message`, `steps_json`,
`containers_json`, `log_bytes`, `log_truncated`, `last_seq`. Indexes as `application_runs`, active index
`ux_docker_application_runs_active_host`.

`docker_application_run_logs`: as `application_run_logs`.

## Runs

| Mode | Steps |
|---|---|
| Plan | Connect → Check Docker → Validate (`compose config` from stdin: services and images, never the resolved config, which may show values) → Plan changes (`compose --dry-run up -d --remove-orphans` from stdin: per container create / recreate / start / remove / unchanged, images to pull; stored as `changes_json`) → Status |
| Apply | Connect → Check Docker → Validate → Plan changes (the same dry run, so every apply records what it changed) → Write compose → Pull (`compose pull --ignore-buildable`) → Up (`compose up -d --remove-orphans --wait --wait-timeout N`) → Status |
| Uninstall | Connect → Check Docker → Down (`compose down --remove-orphans`, volumes kept) |

"Apply this plan" starts an apply with the plan's compose file (`fromRunId`). Decided 2026-12-04: plan = dry run (option C), like the Kubernetes plan (`dryRun=All`); the main question before a Docker apply is which services get recreated (interrupted).

Every step streams its output lines into the run log. Errors name the step; cancellation stops the SSH command.

## Api

- `GET/POST /workspaces/{ws}/docker-hosts`, `GET/DELETE …/{hostId}`, `POST …/{hostId}/check`
- `GET/POST /workspaces/{ws}/docker-apps`, `GET/PUT/DELETE …/{appId}`, `POST …/{appId}/refresh` (containers),
  `POST …/{appId}/runs`
- `GET /workspaces/{ws}/docker-app-runs`, `GET …/{runId}`, `GET …/{runId}/logs`, `POST …/{runId}/cancel`
- Live: `/hubs/runs` `SubscribeDocker` (lines and steps as `RunLog` / `RunStep`, status as `DockerAppRunStatus`).

Errors: `docs/api/docker.md`.

## Not in phase 1

Secrets, environments, Git sources, Swarm, image builds, container logs / restart, MCP tools, the CLI.
