---
paths:
  - "backend/Src/TimeOps.Sources/**"
  - "backend/Tests/TimeOps.Sources.Tests/**"
---

# Sources engine rules

Design: `docs/superpowers/specs/2026-11-12-sources-engine-design.md`. Plan of the whole Git source feature:
`docs/application-delivery.md` Order item 5.

## Boundary

- `TimeOps.Sources` references **no** TimeOps project, no EF Core, no ASP.NET. Allowed: CliWrap,
  `Microsoft.Extensions.*.Abstractions`; BCL (`System.Formats.Tar`, `System.Text.Json`).
- No database and no knowledge of workspaces or stored credentials: callers pass a `SourceLocation` (URL + opaque
  cache scope = the workspace id), already-decrypted `SourceCredentials` and a revision. It writes only under
  `SourcesOptions.CacheDirectory`.
- **git CLI only** (CliWrap, no shell); LibGit2Sharp was rejected (no SSH, no shallow fetch by SHA). git ≥ 2.32.
- **Linux and macOS only**: `PlatformGuard` throws `NotSupported` on Windows before touching disk; CA1416 is
  suppressed inside the engine project only (an assembly-level `[UnsupportedOSPlatform]` would warn at every caller).
  Windows is not planned: TimeOps runs on Linux servers (`docs/roadmap.md`).
- Errors are `SourceException(SourceErrorKind, message)`; callers map kinds to their own `AppError` codes.

## Running git (`Git/GitEnvironment`)

Every inherited `GIT_*` variable of the host is cleared (`GIT_TRACE_CURL` would write the header to a file). Every process gets: `GIT_CONFIG_NOSYSTEM=1`, `GIT_CONFIG_GLOBAL=<cache>/gitconfig-empty`, `GIT_TERMINAL_PROMPT=0`,
no `GIT_ASKPASS` / `SSH_ASKPASS`, `GIT_ALLOW_PROTOCOL=<AllowedSchemes>`, `LC_ALL=C`, and through `GIT_CONFIG_*`:
`credential.helper=` (empty), `http.followRedirects=initial`, `core.autocrlf=false`. A token is only
`http.<scheme>://<host>/.extraHeader = Authorization: Basic …`: **never** in arguments, URLs, `.git/config`, the cache,
logs or exception messages. stderr is masked (`SecretMask`) before classification and shortening.

## Cache and snapshots

- `repos/<key>/` bare repository, key = SHA-256(scope + "\n" + normalized URL)[..32]: the scope in the key stops one
  workspace's private fetch from serving another. `repos/<key>.lock`: in-process semaphore + exclusive file lock.
- Stale `*.lock` files of a killed git are deleted under the entry lock before fetching.
- Fetch: `--depth 1 <sha>:refs/timeops/<sha>`; any non-auth / non-network failure → every branch and tag once
  (`--unshallow` when shallow). Used commits keep a `refs/timeops/<sha>` ref so `git gc` never drops them.
- Snapshot: `git archive` streamed into `TarReader` under `work/<kind>-<id>/src/`; no `.git`. Refused
  (`UnsafeContent`): paths outside, symlinks leaving `RootPath` (also siblings of `SubPath`), hard links, special
  files, writing **through** a symlink already on disk (`a -> .`, `a/b -> ..`), and an entry that already exists
  (duplicates, case / Unicode collisions), a link target with `..` after a name (`a/../b`: the system climbs from where
  `a` leads), and, once all is written, any link that resolves on disk (like `realpath`) outside `RootPath` or through
  more than 40 links (SEC-55: links chained so that each looks inside as text). Limits checked before each entry (`LimitExceeded`). After the end marker the rest of the stream (git's zero padding) is read and dropped, at most 64 KiB (more → `UnsafeContent`): closing the pipe early kills git with SIGPIPE (exit 141). Any failure or cancellation deletes the work directory.
- Cleanup: `SourceSnapshot.DisposeAsync` per use; `ISourceCache.PruneAsync` for abandoned work dirs (owner inactive,
  older than `MaxWorkAgeHours`, no `.owner`), entries unused for `CacheMaxAgeDays`, LRU over `CacheMaxBytes`, daily
  `git gc`; locked entries are skipped. `RemoveAsync` / `RemoveScopeAsync` when a repository / workspace is deleted.

## Tests

Real git over `file://` (`Support/GitRepoBuilder`), a logging / failing / sleeping wrapper (`Support/FakeGit`), and a
smart-HTTP server requiring a token (`Support/HttpGitServer`: `git http-backend` as CGI). No network, no database.

## Callers

- Application runs (`AppRunExecutionService`, step "Fetch source"): owner `app-run` + run id; the snapshot is disposed
  when the run ends. `SourceCacheWorker` (Api, hourly) prunes with `isOwnerActive` = the run is queued or running
  (`IAppRepository.IsRunActiveAsync`); other owner kinds count as inactive.
- What a fetched path holds is read in Infra (`Services/Apps/GitSourceLayout`), never in `TimeOps.Kubernetes`, which
  only receives a local chart path.

