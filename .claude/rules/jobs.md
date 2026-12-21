---
paths:
  - "backend/Src/TimeOps.Api/Workers/**/*.cs"
  - "backend/Src/TimeOps.Cli/**/*.cs"
  - "backend/Src/TimeOps.Application/Features/**/*.cs"
  - "backend/Src/TimeOps.Infra/Jobs/**/*.cs"
  - "backend/Src/TimeOps.Infra/Services/Outbox/**/*.cs"
  - "backend/Src/TimeOps.Infra/Repos/OutboxMessageRepository.cs"
---

# Runs and jobs (provisioning runs, builds, deploys)

## Source of truth

- **The table is the source of truth.** A run/job row is inserted (`Queued` or `Running`) before work starts.
- Statuses: `Queued → Running → Succeeded | Failed | Cancelled | Interrupted`.
- A running row carries `OwnerId` (the process) and `LeaseExpiresAt`; the owner extends the lease while it works.

## Coordination: database only, never in-process locks

- **Who runs what is decided in the database, never in memory.** Exclusivity ("one at a time", "already running",
  "claimed by", "done once") is a row: a compare-and-swap claim (`ExecuteUpdateAsync ... WHERE status = <expected>`;
  1 row = claimed, 0 rows = someone else has it) that writes the owner and a **lease timestamp** (`OwnerId` +
  `LeaseExpiresAt` on runs, `locked_by` + `locked_until` on outbox messages). The owner renews the lease while it
  works; a sweep treats an expired lease as a dead owner. Works the same on SQLite and Postgres (no `SKIP LOCKED`, no
  advisory locks).
- **Forbidden for coordination**: a `static` field, a singleton holding `lock`, `SemaphoreSlim`, `Monitor`,
  `ConcurrentDictionary`/`HashSet` of "running" ids, a `bool isRunning` flag, or any other in-process state. It is
  lost on restart (work looks running forever or runs twice), invisible to a second process (CLI, another replica),
  and untestable across processes.

  ```csharp
  // Wrong: process memory decides
  public sealed class RouteSyncService
  {
      private static readonly SemaphoreSlim Gate = new(1, 1);
      private static readonly HashSet<Guid> Running = [];
  }

  // Right: the row decides
  var claimed = await repo.TryClaimAsync(id, owner, now, now + lease, ct); // CAS on status + lease
  if (!claimed) return;                                                    // another worker has it
  ```

- **Allowed** (not coordination):
  - Thread safety of an object's **own private state** inside one operation (a reporter's `lock` around its line
    buffer, `Interlocked` on a dispose flag).
  - **Wake-up signals** (`Channel<Guid>`, `IOutboxSignal`): they only wake a worker, which then reads and
    claims rows in the DB. Losing a signal (restart) only delays work until the next interval tick.
  - Caches of read-only data that can be rebuilt from the DB.
- **Known debt** (process-wide gates kept for now; move them to a DB claim when the code is touched): `SetupLock`,
  `LoginLock` (`Infra/Services/Auth/ProcessLocks.cs`), `SecretApplyGate` (`SecretApplySequencer`). Do not add new ones.

## Outbox (background work after a change)

Guide: `docs/outbox.md`. When a change needs work done later (rewrite proxy routes, later secret apply, DNS, webhooks),
save an `outbox_messages` row **in the same unit of work** (`IOutbox.EnqueueAsync`, then `IOutboxSignal.Notify()`
after the save); never a status flag on business rows alone (a delete leaves no row to carry it). `OutboxWorker` claims
every due message of one (type, aggregate) at once (compare-and-swap, `locked_by` + `locked_until`, heartbeat every
third of `Outbox:LeaseSeconds`), runs the type's `IOutboxHandler`, then `processed`, backoff, or `failed` at
`MaxAttempts`; an expired lease puts the messages back to pending. Handlers are idempotent (at-least-once), never rely on the outbox for per-aggregate exclusivity (best effort across
replicas: take a lease of their own when it matters, like the route sync's host lease), and read the
current state. Not for user-visible runs (run tables) or periodic checks (timers).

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

**Secret "save and apply"** (`apply_items`, `ISecretApplySequencer`): the DB is the queue. `AdvanceAsync`
starts, per cluster, the next pending item through `IAppRunService.StartAsync` (its locks decide; a busy cluster or
node leaves the item pending), re-running the application's last successful apply. It runs after the request, after
every application run (`LeasedRunWorker.AfterRunAsync`) and on start and every sweep tick (`SweepExtraAsync`), so a
restart resumes the sequence. One advance at a time per process (`SecretApplyGate`); across replicas an item can at
worst start twice (the same snapshot applied again).

## Docker application runs (implemented)

`DockerAppRunWorker` (Api) + `IDockerAppRunExecutionService` (Infra), same `LeasedRunWorker` base and options. Tables
`docker_application_runs` / `docker_application_run_logs`; `DockerAppRunReporter` shares `RunLogChunker`. **A busy host
queues** (spec `2026-12-14-docker-run-queue-design.md`): a run is always accepted as queued; one **running** run per Docker
host (filtered unique index on `status = 'running'`); the claim takes a queued run only when its host has no running run
nor an older queued one and its server no queued or running provisioning run. When a Docker or provisioning run ends, and
on every sweep tick, the queued Docker runs are enqueued again (a wake-up; the claim decides). Starting a provisioning
run while a Docker run is queued or running on the server's host is still refused (`RUN_DOCKER_BUSY`).
Live events reuse `RunLog`/`RunStep` (`SubscribeDocker`) plus `DockerAppRunStatus`. Spec:
`docs/superpowers/specs/2026-12-04-docker-target-design.md`.

## Build runs (implemented)

`BuildRunWorker` (Api) + `IBuildRunExecutionService` (Infra), same `LeasedRunWorker` base and options. Tables
`build_runs` / `build_run_logs`; `BuildRunReporter` shares `RunLogChunker`. One active build per Docker host (filtered
unique index). Steps: Fetch source → Connect → Build image → Clean up images (`Builds:ImagesToKeep`); the checkout is removed when the build ends (repository
snapshots are owned by `build-<id>`, and `SourceCacheWorker` asks `IBuildRunRepository.IsActiveAsync` for leftovers).
Live events on `/hubs/builds` (`Subscribe`, `RunLog` / `RunStep` / `BuildStatus`). A rebuild is a new build. Spec:
`docs/superpowers/specs/2026-12-12-builds-design.md`.

## Pipeline runs (implemented)

`PipelineRunWorker` (Api) + `IPipelineRunExecutionService` (Infra), same `LeasedRunWorker` base and options. Tables
`pipeline_runs` / `pipeline_run_steps`. One active run per pipeline (filtered unique index).

- A pipeline run **starts ordinary runs and waits for them**: a build step calls `IBuildService.StartAsync` and reads the
  build's status from the database every second. It never builds, locks a host or copies a log itself.
- **A new DI scope for every call into the child's service**: it shares its scope's `AppDbContext`, whose tracked entities
  would answer with an old status.
- A deploy step sets its variable through `IVariableService`, then calls `IDockerAppRunService.StartApprovedAsync` per
  application, one after the other. **The worker has no user**: permissions and typed environment names are checked at the
  start, the confirmed environment ids are kept on the run (`approved_environments_json`), and an application in a
  protected environment that is not among them is not applied. A child is cancelled through the repository and
  `IRunCancellation`, not `CancelAsync` (it needs a user). Nothing already applied is undone.
- All commits are resolved (`IBuildSources.ResolveAsync`) and saved before the first build.
- A busy host (`BUILD_HOST_BUSY`) means wait, at most 30 minutes. The first step that does not succeed ends the run
  `failed`; later steps are `skipped`.
- Cancel (or an unexpected error) cancels the child and waits for it to end; when TimeOps stops, the child's own worker
  interrupts it. An interrupted pipeline run is never resumed.

Live events on `/hubs/pipelines` (`Subscribe`, `PipelineRunStatus` / `PipelineRunStep`); the log comes from `/hubs/builds`
or `/hubs/runs` (the child's kind).
Spec: `docs/superpowers/specs/2026-12-20-pipelines-design.md`.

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
