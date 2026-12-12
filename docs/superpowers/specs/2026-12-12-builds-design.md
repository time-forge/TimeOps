# Builds (design, 2026-12-12)

Step 2 of "Builds" (`docs/roadmap.md` §2; step 1 = the engine, `2026-12-12-builds-engine-design.md`): build a Docker
image from a connected **Repository** on a chosen **Docker host**, watch the log live (also after a page refresh), keep
a history, cancel, rebuild.

Decided with the user (2026-12-12):

- The build runs on a **Docker host picked per build** (over SSH, like Docker application runs); the image stays on that
  host (`--load`). No registry yet (step 3).
- A build is a **one-off run** with a **Rebuild** action (same inputs again). Saved build configurations (for webhooks)
  come later.
- Builds is a **feature of its own inside the Api**, written so it can later move to an application of its own: own
  service, endpoints, tables and worker, and it reaches the rest of TimeOps **only through two ports**.

## What "through ports" means

A port is an interface the Builds feature declares for what it needs from outside; Infra implements it with the
existing features. The Builds service never injects another feature's repository or service.

```csharp
// TimeOps.Application/Features/Builds/Ports.cs
public interface IBuildSources            // "give me the code"
{
    Task<BuildSourceInfo?> FindAsync(Guid workspaceId, BuildSource source, CancellationToken ct);   // display name; null = gone / not allowed
    Task<IBuildCheckout> CheckoutAsync(Guid workspaceId, BuildSource source, Guid buildId, CancellationToken ct);
}                                          // IBuildCheckout: Directory, CommitSha (null for a path), DisposeAsync

public abstract record BuildSource         // kind = repository | path (more kinds later, e.g. a volume)
{
    public sealed record Repository(Guid RepositoryId, string Revision) : BuildSource;
    public sealed record Path(string Directory) : BuildSource;   // a directory on the TimeOps machine, later a mounted volume
}

public interface IBuildHosts               // "give me a machine to build on"
{
    Task<BuildHostInfo?> FindAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);        // name
    Task<IBuildHostSession> OpenAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);
}                                          // IBuildHostSession: IBuildShell Shell, DisposeAsync (closes SSH)
```

**Source kinds.** `repository` (a connected Repository + revision) and `path` (a directory). A path build is allowed
only inside a root listed in host config `Builds:PathRoots` (absolute directories; **empty by default = path builds
refused**, `BUILD_PATH_NOT_ALLOWED`): a free path would let a user build, and so read, any file of the TimeOps machine
(its database, its config). The path is resolved (symlinks included) and must stay inside the root. Later a mounted
volume is a root, or a kind of its own.

**Build methods.** `build_method` = `dockerfile` (the only one now; engine `ImageBuilder`). Later `railpack` (a BuildKit
frontend, no Dockerfile needed) is another value of the same column and request field; the run and page do not change.

Today: `IBuildSources` = `SourceRepository` + credential library + `TimeOps.Sources` (as application runs fetch charts);
`IBuildHosts` = `DockerHost` + `DockerHostSessions` (SSH, pinned host key). Moving Builds out later = implement these two
interfaces with HTTP calls to TimeOps (or give the new app its own copies); the service, worker, tables, endpoints and
page move unchanged.

## Data

Two tables, same shape as the other run tables (`.claude/rules/jobs.md`). **`workspace_id` on both** (the tenant: every
query and route is scoped by it; FK to `workspaces` with cascade, so deleting a workspace removes its builds). **No
foreign key to `source_repositories` or `docker_hosts`**: the run stores their ids plus a name snapshot, so history
survives a deleted repository or host, and the tables do not tie Builds to those features' tables.

`build_runs` (C# `BuildRun`, `AggregateRoot`):

| Column | Notes |
|---|---|
| `id`, `workspace_id` | v7 id; tenant |
| `source_kind` | `repository` \| `path` |
| `build_method` | `dockerfile` (later `railpack`, …) |
| `repository_id`, `repository_name` | repository builds; no FK; name snapshot (≤ 63) |
| `source_path` | path builds: the directory (≤ 1000) |
| `docker_host_id`, `docker_host_name` | no FK; lock scope; name snapshot (≤ 200) |
| `revision` | repository builds: requested branch / tag / SHA (≤ 255) |
| `commit_sha` | repository builds: resolved commit (≤ 64), set by the fetch step |
| `dockerfile_path`, `context_path` | relative paths (≤ 500); context `.` = repository root |
| `image_name`, `image_tag` | requested name (default = repository name, or the directory name), tag (default = short commit SHA, or `latest` for a path) |
| `image_id` | `sha256:…` after success |
| `no_cache`, `timeout_seconds` | |
| `status`, `owner_id`, `lease_expires_at`, `queued_at`, `started_at`, `finished_at`, `triggered_by` | as every run |
| `error_message`, `steps_json`, `log_bytes`, `log_truncated`, `last_seq` | as every run |
| `context_bytes`, `rebuild_of_id` | context size; the run this one repeats (no FK) |

`build_run_logs` (C# `BuildRunLog`): **the log lines live here, in chunks, not in the run row** (`seq_from`..`seq_to`,
`step_id`, `content`), exactly like `docker_application_run_logs`; FK `(workspace_id, run_id)` → `build_runs` cascade.

Indexes: `(workspace_id, queued_at)` (list, newest first), `(workspace_id, repository_id, queued_at)` (filter),
`(status)` (worker: queued ids, expired leases), filtered unique `(docker_host_id) WHERE status IN (queued, running)`
(**one active build per Docker host**; a second gets `BUILD_HOST_BUSY` naming the active build). Builds do not lock
against Docker application runs (they touch no compose project). Migrations for SQLite and Postgres; `docs/database.md`.

## Live log, also after a refresh

Nothing new to invent: Builds plugs into what runs already use.

1. The worker's reporter (`BuildRunReporter`, on `RunLogChunker` like `DockerAppRunReporter`) numbers each engine log
   line, appends it to `IRunLogBuffer` (memory, until flushed), pushes it live (`IRunEvents.LineAsync` → SignalR group
   of the run, through `IBuildEvents`), and writes chunks to `build_run_logs` (flush interval / size / step end). Status
   changes go out as `BuildStatus` events.
2. The page loads the run + stored lines over REST, then `Subscribe(workspaceId, runId, lastSeq)` on **its own hub
   `/hubs/builds`** (`BuildsHub`, `IBuildEvents`; `RunsHub` / `IRunEvents` are not touched, so the hub moves with the
   feature) returns the buffered lines above `lastSeq` and joins the group. A refresh repeats 1–2, so nothing is lost or doubled
   (the frontend hook `use-run-log` dedupes by `seq`; it gets a `build` kind).

## Flow

`POST /workspaces/{ws}/builds` → `IBuildService.StartAsync`: validate, repository and host exist (ports), host free,
insert `queued` run, enqueue → `BuildRunWorker` (`LeasedRunWorker`: claim with owner + lease, renew, expired →
interrupted) → `IBuildRunExecutionService.ExecuteAsync`:

1. **Fetch source**: `IBuildSources.CheckoutAsync` (repository: resolve revision → SHA, snapshot directory, records
   `commit_sha`; path: the allowed directory itself, read in place).
2. **Build image**: `IBuildHosts.OpenAsync` → `ImageBuilder.BuildAsync` with context = snapshot + `context_path`,
   Dockerfile, tag `image_name:image_tag`, `--load`, timeout. Records `image_id`, `context_bytes`.
3. Finish `succeeded` / `failed` (engine message) / `cancelled` (user) / `interrupted` (shutdown). Snapshot and SSH
   session disposed in `finally`.

Cancel: queued → cancelled at once; running → `IRunCancellation` → the engine's token → SSH.NET sends a signal to the
remote command, the build script stops docker and removes its work directory (engine spec step 7).

## SSH: one addition

`IRemoteShell` (Provisioning) gets `RunStreamingAsync(string command, Stream stdin, …)`: the existing string version
copies a string; the build streams the context archive. `SshNetConnector` implements it with the same
`SshCommand.ExecuteAsync(token)` (cancellation sends a signal to the remote process). Test doubles keep a default that
throws `NotSupportedException`. `SshBuildShell` (Infra) adapts it to the engine's `IBuildShell`.

## API

| Method | Route (under `/api/v1/workspaces/{workspaceId}`) | Result |
|---|---|---|
| `POST` | `/builds` | `StartBuildRequest` (sourceKind `repository` \| `path`; repositoryId + revision, or sourcePath; dockerHostId; buildMethod? = `dockerfile`; dockerfilePath?, contextPath?, imageName?, imageTag?, noCache?) → `BuildRunResponse` |
| `GET` | `/builds` | `?repositoryId&dockerHostId&status&page&pageSize` → `PagedResponse<BuildRunResponse>` |
| `GET` | `/builds/options` | `BuildOptionsResponse` (pathBuildsEnabled, pathRoots): what the New build form offers |
| `GET` | `/builds/{runId}` | `BuildRunDetailResponse` (run + steps) |
| `GET` | `/builds/{runId}/logs?afterSeq=` | stored lines |
| `POST` | `/builds/{runId}/cancel` | `BuildRunResponse` |
| `POST` | `/builds/{runId}/rebuild` | new queued run with the same inputs (same revision text: a branch resolves again) |

Errors (`BuildErrors`, prefix `BUILD_`): `BUILD_NOT_FOUND`, `BUILD_REPOSITORY_NOT_FOUND`, `BUILD_HOST_NOT_FOUND`,
`BUILD_HOST_BUSY`, `BUILD_NOT_CANCELLABLE`, `BUILD_PATH_NOT_ALLOWED`, validation. Documented in `docs/api/builds.md`. Same roles as Docker
application runs. Builds are not audited, as Docker application runs are not (the build row records who started it).

## Page

Menu **Builds** (Source & build). `/builds`: table (image, source, host, status, queued,
duration), status filter, **New build** dialog: source (Repository; Path only when `Builds:PathRoots` is set), repository (select), revision (default the repository's
default branch, `HEAD`), Docker host (select), Dockerfile (`Dockerfile`), context (`.`), image name (repository name),
tag (empty = short SHA), no cache. `/builds/$runId`: header (status, repository@sha, image `name:tag`, image id, host,
times), steps, **live log** (the run log component of Docker application runs), **Cancel** while active, **Rebuild**
when ended. User guide: `docs/user-guide/builds.md`.

## Not in this step

Registries and push (step 3), build args and secrets (secret groups), saved build configurations, webhooks, Kubernetes
builder (step 4), using a built image from a Docker app form (the user types the tag for now), image cleanup.

## Changes to existing code (approved 2026-12-12)

Kept to additions; each was approved before coding (AGENTS.md "Changing existing code"):

- `IRemoteShell.RunStreamingAsync(string, Stream, …)` overload (default throws, old method unchanged) + `SshNetConnector`.
- `SourceCacheWorker`: owner kind `build` asks `IBuildRunRepository.IsRunActiveAsync` (else a running build's snapshot
  counts as abandoned).
- `use-run-log` gets a `build` kind with its own hub path; the other kinds behave as before.
- Wiring by added lines only: `InfraSetup`, `Program.cs` (worker, `MapHub`, `Builds` options), migrations (both
  providers), `WorkspaceDeleteTests`, frontend nav / route tree / OpenAPI types, docs.

## Docs to update in the same change

`AGENTS.md` (layout: `TimeOps.Builds`; dependency rule: Builds ◀── Application), `.claude/rules/builds.md` (engine +
feature rules, the ports, cancellation contract, `\z` rule), `.claude/rules/jobs.md` (Build runs section),
`docs/roadmap.md` (§2 items, nav "Builds" built), `docs/database.md`, `docs/api/builds.md`, `docs/user-guide/builds.md`.

## Old images (added 2026-12-12)

Decided with the user: keep **3** per image name per host (`Builds:ImagesToKeep`, appsettings through
`ISettingsService.GetBuilds()`, 0 = off), cleaned **automatically** at the end of every successful build (no button).

- Step **Clean up images** after Build image, on the build's own SSH session, while the build holds the host's
  one-active-build lock.
- Candidates: tagged images of the build's image name carrying `io.timeops.build` and
  `io.timeops.workspace=<this workspace>` (docker's own label and reference filters). Hand-built images, another
  workspace's and other names are never listed.
- `BuildImageRetention.ToRemove`: the newest N by creation time stay, and the image just built always stays (a cached
  build may keep an older creation time).
- Removal is `docker rmi <name:tag>` without force: an image a container uses (running or stopped) is kept with
  docker's reason in the log; removing one tag of an image with several only removes that tag.
- A failure (list or remove) is a log line `! Cleaning up old images failed …`; the build stays succeeded.
- Known limit: a built image is on no registry, so a Docker app pointing at a removed tag cannot pull it. "Deploy from a
  build" will protect the images applications reference.
