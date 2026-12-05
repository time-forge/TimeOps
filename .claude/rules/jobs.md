---
paths:
  - "backend/Src/TimeOps.Api/Workers/**/*.cs"
  - "backend/Src/TimeOps.Cli/**/*.cs"
  - "backend/Src/TimeOps.Application/Features/**/*.cs"
  - "backend/Src/TimeOps.Infra/Jobs/**/*.cs"
---

# Runs and jobs (provisioning runs, builds, deploys)

## Source of truth

- **The table is the source of truth.** A run/job row is inserted (`Queued` or `Running`) before work starts.
- Statuses: `Queued → Running → Succeeded | Failed | Cancelled | Interrupted`.
- A running row carries `OwnerId` (the process) and `LeaseExpiresAt`; the owner extends the lease while it works.

## Interrupted work

- On start, mark `Interrupted` only rows whose **lease has expired**. Never use the status alone: another CLI
  process or Api worker may be running it right now.
- **Never re-run interrupted work automatically**: a step may already have changed a server, pushed an image or
  deployed half-way. The user starts a new run.
- One `apply` per cluster at a time (and one deploy per app): a second attempt fails with a clear message naming
  the owner.

## Where the work runs

- **CLI**: in-process, in the command's DI scope. Ctrl+C cancels the `CancellationToken` → status `Cancelled`.
- **Api**: `BackgroundService` reading an in-memory `Channel<Guid>` behind `IBuildQueue`. The channel only wakes
  the worker; on start, `Queued` rows are re-enqueued oldest first. Each job runs in its own DI scope and calls the
  same Application service the CLI uses.

## Execution

- Limit concurrency (configurable, validated at startup).
- External commands (SSH, git, buildx/buildctl, kubectl, helm) get the run's `CancellationToken` and a timeout.
- One DB write per state change, not per log line. Mask secrets before logging or persisting output.
- Clean up temp workspaces in `finally`.

## Provisioning runs (implemented)

`RunWorker` (Api) + `IRunExecutionService` (Infra): claim = `ExecuteUpdate` queued → running with owner + lease, lease
renewed every `Provisioning:LeaseRenewSeconds`, expired leases → `interrupted` on start, queued re-enqueued. Logs:
`RunReporter` numbers lines per run, pushes them live (`IRunEvents` → SignalR `/hubs/runs`), stores chunks (flush
interval / chunk size / step end). Sensitive inputs of queued runs live in memory only (`RunInputVault`).

## Application runs (implemented)

`AppRunWorker` (Api) + `IAppRunExecutionService` (Infra), same lease/claim/sweep code as provisioning
(`LeasedRunWorker` base; `Provisioning` options for lease, concurrency and log limits). Tables `application_runs`
(steps and per-object results as bounded JSON) and `application_run_logs`; `AppRunReporter` shares numbering and
chunking with `RunReporter` (`RunLogChunker`). One active run per cluster (filtered unique index); the run executes its
snapshot. Each worker has its own `MaxConcurrentRuns` limit. Worker-side repository methods (claim, renew, sweep,
queued ids, find for execution) take no workspace id, as for provisioning runs. Live events reuse `RunLog`/`RunStep` on `/hubs/runs` (`SubscribeApp`) plus `AppRunStatus`.

**Secret "save and apply"** (`secret_apply_items`, `ISecretApplySequencer`): the DB is the queue. `AdvanceAsync`
starts, per cluster, the next pending item through `IAppRunService.StartAsync` (its locks decide; a busy cluster or
node leaves the item pending), re-running the application's last successful apply. It runs after the request, after
every application run (`LeasedRunWorker.AfterRunAsync`) and on start and every sweep tick (`SweepExtraAsync`), so a
restart resumes the sequence. One advance at a time per process (`SecretApplyGate`); across replicas an item can at
worst start twice (the same snapshot applied again).

## Docker application runs (implemented)

`DockerAppRunWorker` (Api) + `IDockerAppRunExecutionService` (Infra), same `LeasedRunWorker` base and options. Tables
`docker_application_runs` / `docker_application_run_logs`; `DockerAppRunReporter` shares `RunLogChunker`. One active run
per Docker host (filtered unique index); a provisioning run on the host's server and a Docker run exclude each other.
Live events reuse `RunLog`/`RunStep` (`SubscribeDocker`) plus `DockerAppRunStatus`. Spec:
`docs/superpowers/specs/2026-12-04-docker-target-design.md`.

## Application health checks (implemented)

Spec: `docs/superpowers/specs/2026-12-05-app-health-monitoring-design.md`. Observation only: no lease, no run status (a
missed or repeated round is harmless).

- **Base loop** (`AppHealthWorker`, kind-agnostic): sleep the kind's interval (read from `ISettingsService` every round;
  the first round one interval after start), list every application of the kind (all workspaces), prune `app_health`
  rows of deleted ones, then check each deployed one in its own scope (`MaxParallelism`, per-application timeout). The
  kind's existing service records the health itself (`IAppHealthService`), exactly as a page check. A failing application
  or round is logged and skipped. Off in tests (`HealthCheck:Enabled`, `DockerHealthCheck:Enabled`); tests call
  `RunRoundAsync`.
- **Cluster** (`ClusterAppHealthWorker`): `GetHealthCheck()` (5 minutes, 4 at a time, 30 s), `IAppRepository.ListHealthTargetsAsync`,
  `IAppResourceService.GetTreeAsync`.
- **Docker** (`DockerAppHealthWorker`): `GetDockerHealthCheck()` (5 minutes, 4 at a time, 60 s: SSH),
  `IDockerAppRepository.ListHealthTargetsAsync`, `IDockerAppService.RefreshAsync` (stores the containers and records the
  health); an application with an active run is skipped (the run records the health at its end).

## Scaling

The Api design assumes a single instance. With several replicas (Postgres only), replace `IBuildQueue` with a
DB-backed claim (compare-and-swap `ExecuteUpdateAsync` on status + lease); callers do not change.
