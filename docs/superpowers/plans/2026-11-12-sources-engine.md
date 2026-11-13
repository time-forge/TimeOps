# Sources engine Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A new engine project `TimeOps.Sources` that resolves a Git revision to a SHA, fetches it into a per-tenant cache and extracts a guarded, read-only snapshot; plus its test project.

**Architecture:** git CLI through CliWrap with an isolated environment (no shell, no machine config, token only in env). Bare repository per (scope, URL) as cache, `git archive` streamed into `TarReader` for snapshots, lock file + in-process semaphore per repository, prune driven by the caller's "is this owner active" answer. No database, no other TimeOps project.

**Tech Stack:** .NET 10, CliWrap 3.10.5, `System.Formats.Tar`, `System.Text.Json`, xunit v3, git ≥ 2.32.

**Spec:** `docs/superpowers/specs/2026-11-12-sources-engine-design.md`

## Global Constraints

- `TimeOps.Sources` references no TimeOps project, no EF Core, no ASP.NET; packages: CliWrap, `Microsoft.Extensions.DependencyInjection.Abstractions` only if needed.
- Linux and macOS only: on Windows every public call throws `SourceException(SourceErrorKind.NotSupported, ...)` before touching disk.
- git minimum 2.32, checked once per `GitSources` instance (`git --version`); missing binary → `GitMissing`.
- No literal outside constant declarations (AGENTS.md "No magic strings"); time from `TimeProvider`, UTC `DateTime`.
- A token never appears in arguments, URLs, files under `CacheDirectory`, exception messages, `ToString()` output.
- **Agents never commit** (AGENTS.md): every "checkpoint" step leaves changes uncommitted for the user's review.
- Run all engine tests with `cd backend && ~/.dotnet/dotnet test --project Tests/TimeOps.Sources.Tests` (use `dotnet` if on PATH).
- Test names `Action_Condition_ExpectedResult`; no `Task.Delay` for timing assertions (fake `TimeProvider`: `Microsoft.Extensions.TimeProvider.Testing` is fine in the test project if already in `Directory.Packages.props`, else a 10-line `FakeTime : TimeProvider` in `Support/`).

## Review Focus

1. Branch names with slashes (`feature/x`) resolve and fetch like any branch — test in Task 4.
2. An empty repository (no commits) → `ResolveAsync("HEAD")` gives `RevisionNotFound`, not a parse crash — test in Task 4.
3. `https://Host/org/repo.git` and `https://host/org/repo/` share one cache entry — test in Task 2.
4. Cancellation during checkout leaves no work directory and releases the lock (next checkout succeeds) — test in Task 6.
5. File names with spaces and non-ASCII characters (`values prod.yaml`, `ünïcode.yaml`) extract unchanged — test in Task 6.

---

### Task 1: Project scaffold, options, errors, platform guard

**Files:**
- Create: `backend/Src/TimeOps.Sources/TimeOps.Sources.csproj` (copy the Kubernetes csproj shape: CliWrap only, `InternalsVisibleTo TimeOps.Sources.Tests`, boundary comment)
- Create: `backend/Src/TimeOps.Sources/SourcesOptions.cs`, `SourceException.cs`, `PlatformGuard.cs`
- Create: `backend/Tests/TimeOps.Sources.Tests/TimeOps.Sources.Tests.csproj` (same shape as `TimeOps.Kubernetes.Tests.csproj`)
- Create: `backend/Tests/TimeOps.Sources.Tests/SourcesOptionsTests.cs`
- Modify: `backend/TimeOps.slnx` (add both projects under `/Src/` and `/Tests/`)

**Interfaces:**
- Produces:
  - `public sealed class SourcesOptions { const string Section = "Sources"; string GitPath = "git"; string CacheDirectory = ""; int CommandTimeoutSeconds = 120; IReadOnlyList<string> AllowedSchemes = ["https"]; int MaxFiles = 20_000; long MaxFileBytes = 50 MiB; long MaxSnapshotBytes = 256 MiB; int MaxWorkAgeHours = 24; int CacheMaxAgeDays = 7; long CacheMaxBytes = 5 GiB; const int MinTimeoutSeconds = 5, MaxTimeoutSeconds = 900; string? Validate() }` — `Validate()` returns the first problem or null (host calls it from `.Validate(...)` in step 2).
  - `public enum SourceErrorKind { InvalidInput, GitMissing, AuthenticationFailed, RepositoryNotFound, RevisionNotFound, AmbiguousRevision, PathNotFound, Unreachable, TimedOut, LimitExceeded, UnsafeContent, NotSupported, Failed }`
  - `public sealed class SourceException(SourceErrorKind kind, string message, Exception? inner = null) : Exception` with `Kind`.
  - `internal static class PlatformGuard { static void EnsureSupported(); }` throws `NotSupported` with message `"Sources are not supported on Windows yet."` when `OperatingSystem.IsWindows()`.

- [ ] **Step 1: Write failing tests** `Validate_Defaults_WithCacheDirectory_ReturnsNull`, `Validate_EmptyCacheDirectory_ReturnsProblem`, `Validate_TimeoutOutOfRange_ReturnsProblem` (4 and 901), `Validate_UnknownScheme_ReturnsProblem` (`"ftp"`; allowed set is `https`, `http`, `file`).
- [ ] **Step 2: Run** `dotnet test --project Tests/TimeOps.Sources.Tests` → compile failure.
- [ ] **Step 3: Implement** the files above; add both projects to `TimeOps.slnx`.
- [ ] **Step 4: Run** tests → PASS; `dotnet build TimeOps.slnx` → 0 errors, 0 warnings.
- [ ] **Step 5: Checkpoint** (no commit).

### Task 2: Input types (location, credentials, revision, options, owner)

**Files:**
- Create: `backend/Src/TimeOps.Sources/SourceLocation.cs`, `SourceCredentials.cs`, `ResolvedRevision.cs`, `CheckoutOptions.cs`, `WorkOwner.cs`, `SourceInput.cs` (revision and sub-path validation)
- Test: `backend/Tests/TimeOps.Sources.Tests/SourceInputTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class SourceLocation { string Url; string NormalizedUrl; string CacheScope; string Scheme; string Host; static SourceLocation Parse(string url, string cacheScope, SourcesOptions options); string CacheKey }` — `CacheKey` = first 32 lowercase hex of SHA-256(`CacheScope + "\n" + NormalizedUrl`). Throws `InvalidInput`.
  - `public abstract record SourceCredentials { static readonly SourceCredentials None; sealed record HttpsToken(string Username, string Token); }` — `HttpsToken.EffectiveUsername(string host)`: empty → `x-access-token` (github.com), `oauth2` (gitlab.com), `x-token-auth` (bitbucket.org), else `git`. Override `ToString()` / `PrintMembers` so the token never prints.
  - `public sealed record ResolvedRevision(string Sha, string? Ref)` with `static ResolvedRevision FromRecorded(string sha, string? @ref)` (validates SHA 40/64 hex, ref starts with `refs/`).
  - `public sealed record CheckoutOptions(string? SubPath = null, bool Submodules = false, bool Lfs = false, int? HistoryDepth = null)`.
  - `public sealed record WorkOwner(string Kind, Guid Id)` — `Kind` matches `^[a-z0-9-]{1,30}$`; `DirectoryName` = `$"{Kind}-{Id:N}"`.
  - `internal static class SourceInput { static void ValidateRevision(string); static string? NormalizeSubPath(string?); static bool IsFullSha(string); }`

- [ ] **Step 1: Write failing tests:**
  - `Parse_GitSuffixAndTrailingSlashAndHostCase_SameCacheKey` (`https://GitHub.com/org/repo.git` vs `https://github.com/org/repo/`, same scope).
  - `Parse_SameUrlDifferentScope_DifferentCacheKey`.
  - `Parse_Rejects` theory: `http://h/r` (default options), `ssh://h/r`, `file:///tmp/r`, `https://user:pw@h/r`, `https://h/r?x=1`, `https://h/r#f`, `-https://h`, 501-char URL, empty scope.
  - `ValidateRevision_Rejects` theory: `""`, `"-x"`, `"a..b"`, `"a b"`, `"a~1"`, `"a^"`, `"a:b"`, `"a\\b"`, 256 chars. Accepts `main`, `feature/x`, `v1.2.3`, `refs/tags/v1`.
  - `NormalizeSubPath_Rejects` theory: `/abs`, `a/../b`, `./a`, `a//b`, 501 chars; `"charts/app/"` → `"charts/app"`; null/empty → null.
  - `HttpsToken_ToString_DoesNotContainToken`; `EffectiveUsername_ByHost` theory.
  - `FromRecorded_ShortSha_Throws`; `WorkOwner_InvalidKind_Throws` (`"App"`, 31 chars).
- [ ] **Step 2: Run** → FAIL (types missing).
- [ ] **Step 3: Implement.** `Uri.TryCreate(..., UriKind.Absolute)`; `NormalizedUrl` = `scheme://host[:port]/path` lowercased scheme + host, path without trailing `/` and `.git`.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Checkpoint.**

### Task 3: Running git (isolated environment, token, masking, errors)

**Files:**
- Create: `backend/Src/TimeOps.Sources/Git/GitRunner.cs`, `Git/GitEnvironment.cs`, `Git/SecretMask.cs`, `Git/GitErrorClassifier.cs`
- Create: `backend/Tests/TimeOps.Sources.Tests/Support/FakeGit.cs` (writes a `#!/bin/sh` wrapper into a temp dir: logs `$@` to a file, optionally sleeps / prints stderr / exits N, otherwise `exec` real `git`)
- Test: `backend/Tests/TimeOps.Sources.Tests/GitRunnerTests.cs`, `GitErrorClassifierTests.cs`

**Interfaces:**
- Consumes: `SourcesOptions`, `SourceLocation`, `SourceCredentials`, `SourceException` (Tasks 1–2).
- Produces:
  - `internal sealed class GitRunner(SourcesOptions options)` with
    `Task<string> RunAsync(IReadOnlyList<string> args, GitCall call, CancellationToken ct)` (buffered stdout) and
    `Task RunPipedAsync(IReadOnlyList<string> args, GitCall call, Func<Stream, CancellationToken, Task> readStdout, CancellationToken ct)`;
    `Task EnsureVersionAsync(CancellationToken ct)` (once; < 2.32 → `NotSupported`, missing → `GitMissing`).
  - `internal sealed record GitCall(string? WorkingDirectory, SourceLocation? Source, SourceCredentials Credentials)`.
  - `internal static class GitEnvironment { static IReadOnlyDictionary<string, string?> Build(SourcesOptions o, GitCall call, string emptyGlobalConfigPath); }`
  - `internal sealed class SecretMask(SourceCredentials c) { string Mask(string text); }` — masks token, `user:token`, base64 of `user:token`.
  - `internal static class GitErrorClassifier { static SourceErrorKind Classify(string maskedStderr); }`

Environment (exact, from spec "Running git"): `GIT_CONFIG_NOSYSTEM=1`, `GIT_CONFIG_GLOBAL=<CacheDirectory>/gitconfig-empty` (created empty), `GIT_TERMINAL_PROMPT=0`, `GIT_ASKPASS` and `SSH_ASKPASS` removed (`null`), `GIT_ALLOW_PROTOCOL=<AllowedSchemes joined by ':'>`, `LC_ALL=C`, `GIT_CONFIG_COUNT`/`KEY_n`/`VALUE_n`: always `credential.helper` = `""`, `http.followRedirects` = `initial`, `core.autocrlf` = `false`; with a token add `http.<scheme>://<host>/.extraHeader` = `Authorization: Basic <base64(user:token)>`.

- [ ] **Step 1: Write failing tests:**
  - `Build_WithToken_HeaderOnlyInEnvironment_ScopedToHost` (asserts key `http.https://example.com/.extraHeader`, value starts with `Authorization: Basic `; no arg contains the token).
  - `Build_WithoutToken_DisablesHelperAndPrompts`.
  - `Mask_ReplacesTokenUserTokenAndBase64` with `****`.
  - `Classify` theory: `"fatal: Authentication failed for 'https://h/r/'"` → `AuthenticationFailed`; `"fatal: could not read Username for 'https://h': terminal prompts disabled"` → `AuthenticationFailed`; `"The requested URL returned error: 403"` → `AuthenticationFailed`; `"remote: Repository not found."` → `RepositoryNotFound`; `"The requested URL returned error: 404"` → `RepositoryNotFound`; `"Could not resolve host: h"` → `Unreachable`; `"Failed to connect to h port 443: Connection refused"` → `Unreachable`; `"boom"` → `Failed`.
  - `Run_MissingBinary_ThrowsGitMissing` (`GitPath` = nonexistent path).
  - `Run_SlowGit_ThrowsTimedOut` (FakeGit sleeps 10 s, `CommandTimeoutSeconds = 5`... use the minimum 5 and a 30 s sleep; asserts kind, process killed).
  - `Run_FailingGit_MessageMaskedAndShortened` (FakeGit prints the token + 3000 chars to stderr, exits 128 → message has no token, ≤ 2000 chars of stderr).
  - `Run_MachineConfig_Ignored`: FakeGit sets `HOME` to a temp dir holding a `.gitconfig` with `url.<bad>.insteadOf = <fixture url>` and `credential.helper = store` before `exec git`; a real `ls-remote` against a fixture still succeeds and no `.git-credentials` file appears in that `HOME`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement.** CliWrap `Cli.Wrap(options.GitPath).WithArguments(args).WithEnvironmentVariables(env).WithValidation(None)`, linked CTS with `CommandTimeoutSeconds`; `Win32Exception` → `GitMissing`; exit ≠ 0 → mask, classify, shorten (2000), throw. `RunPipedAsync` uses `PipeTarget.Create(readStdout)` and buffers stderr.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Checkpoint.**

### Task 4: Resolve (`ls-remote`) and the Git fixture builder

**Files:**
- Create: `backend/Src/TimeOps.Sources/ISourceFetcher.cs`, `GitSources.cs` (implements `ISourceFetcher`; `ResolveAsync` here, `CheckoutAsync` throws `NotImplementedException` until Task 6), `Git/LsRemoteParser.cs`
- Create: `backend/Tests/TimeOps.Sources.Tests/Support/GitRepoBuilder.cs`
- Test: `backend/Tests/TimeOps.Sources.Tests/ResolveTests.cs`, `LsRemoteParserTests.cs`

**Interfaces:**
- Consumes: `GitRunner`, `GitCall`, Task 2 types.
- Produces:
  - `public interface ISourceFetcher { Task<ResolvedRevision> ResolveAsync(SourceLocation source, SourceCredentials credentials, string revision, CancellationToken ct); Task<SourceSnapshot> CheckoutAsync(SourceLocation source, SourceCredentials credentials, ResolvedRevision revision, CheckoutOptions options, WorkOwner owner, CancellationToken ct); }`
  - `public sealed class GitSources(SourcesOptions options, TimeProvider time) : ISourceFetcher` (Task 7 adds `ISourceCache`).
  - `internal static class LsRemoteParser { static ResolvedRevision? Match(string lsRemoteOutput, string revision); }` — throws `AmbiguousRevision`; handles `ref: refs/heads/main\tHEAD` symref lines and peeled `^{}`.
  - Test support: `GitRepoBuilder.Create(string dir)`; `string Commit(IReadOnlyDictionary<string, string> files, string message)` → SHA; `Branch(string name)`; `Checkout(string name)`; `Tag(string name, bool annotated)`; `Symlink(string path, string target)`; `string Url` (`file://...`); `SourcesOptions Options(string cacheDir)` with `AllowedSchemes = ["file"]`.

- [ ] **Step 1: Write failing tests** (real git over `file://`):
  - `Resolve_Head_ReturnsDefaultBranchRef` (`Ref == "refs/heads/main"`, SHA of last commit).
  - `Resolve_Branch_WithSlash_ReturnsBranchSha` (`feature/x`).
  - `Resolve_LightweightTag` and `Resolve_AnnotatedTag_ReturnsPeeledCommitSha`.
  - `Resolve_FullRef_AsWritten` (`refs/tags/v1`).
  - `Resolve_FullSha_NoNetwork` (FakeGit log stays empty; `Ref == null`).
  - `Resolve_ShortSha_ThrowsInvalidInput`; `Resolve_BranchAndTagSameName_ThrowsAmbiguous`; `Resolve_Missing_ThrowsRevisionNotFound`.
  - `Resolve_EmptyRepository_ThrowsRevisionNotFound` (Review Focus 2).
  - `Resolve_MissingRepository_ThrowsRepositoryNotFoundOrFailed` (`file:///nonexistent`; assert kind is not `Failed` only if git's message is classifiable — accept `RepositoryNotFound`).
  - `Resolve_OnWindows_ThrowsNotSupported` — `[Fact(Skip = ...)]` unless Windows; skip on POSIX is fine (documents the guard).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement.** `git ls-remote --symref <url>` (no ref argument; one call), `PlatformGuard.EnsureSupported()` and `EnsureVersionAsync` first; full SHA short-circuits; match order HEAD → `refs/heads/<rev>` → `refs/tags/<rev>` → full ref.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Checkpoint.**

### Task 5: Repository cache (layout, locks, fetch strategy)

**Files:**
- Create: `backend/Src/TimeOps.Sources/Cache/RepositoryCache.cs`, `Cache/RepositoryLock.cs`, `Cache/CacheEntryInfo.cs`, `Cache/CacheLayout.cs`
- Test: `backend/Tests/TimeOps.Sources.Tests/RepositoryCacheTests.cs`

**Interfaces:**
- Consumes: `GitRunner`, `SourceLocation.CacheKey`, `ResolvedRevision`.
- Produces:
  - `internal static class CacheLayout { const string Repos = "repos", Work = "work", Info = ".timeops", LockSuffix = ".lock", Src = "src", OwnerFile = ".owner"; static string RepoDir(SourcesOptions, string key); static string LockFile(...); static string WorkDir(SourcesOptions, WorkOwner); static void EnsureRoot(SourcesOptions) /* 0700 */; }`
  - `internal sealed class RepositoryLock : IAsyncDisposable { static Task<RepositoryLock> AcquireAsync(string lockFile, TimeSpan wait, CancellationToken ct); static RepositoryLock? TryAcquire(string lockFile); }` — process-wide `ConcurrentDictionary<string, SemaphoreSlim>` + `FileStream(FileMode.OpenOrCreate, FileShare.None)`, retry every 200 ms until `wait`.
  - `internal sealed record CacheEntryInfo(string NormalizedUrl, string Scope, DateTime LastUsedAt, DateTime? LastGcAt)` read/written as JSON in `repos/<key>/.timeops`.
  - `internal sealed class RepositoryCache(SourcesOptions o, GitRunner git, TimeProvider time) { Task<string> EnsureCommitAsync(SourceLocation s, SourceCredentials c, ResolvedRevision r, CancellationToken ct) /* returns repo dir; caller holds the lock */ }`

Fetch order (spec "Fetch and cache", two steps like Argo CD): `git init --bare` if missing → `git cat-file -e <sha>^{commit}` → `git fetch --depth 1 --no-tags <url> <sha>` → on failure: `git fetch --no-tags <url> +refs/heads/*:refs/remotes/origin/* +refs/tags/*:refs/tags/*` → still missing: `RevisionNotFound`. Auth / unreachable errors propagate immediately (no fallback). A repository-corruption failure (`cat-file` / fetch says `not a git repository`, `bad object`, `corrupt`) → delete dir, retry once.

- [ ] **Step 1: Write failing tests:**
  - `EnsureCommit_FirstTime_FetchesAndCreatesInfo` (`.timeops` JSON has URL + scope, no token).
  - `EnsureCommit_CachedCommit_NoFetch` (FakeGit log: second call has no `fetch`).
  - `EnsureCommit_NewCommitOnBranch_FetchesAgain`.
  - `EnsureCommit_ServerRefusesShaFetch_FallsBackToFullFetch` — FakeGit makes the `--depth 1 ... <sha>` fetch exit 128 with `error: Server does not allow request for unadvertised object`; assert success and a full fetch in the log.
  - `EnsureCommit_OldShaNotAtTip_Fetched` (rollback: the SHA is an older commit of `main`).
  - `EnsureCommit_UnknownSha_ThrowsRevisionNotFound`.
  - `EnsureCommit_CorruptCache_RefetchesOnce` (truncate `objects/` files / delete `HEAD`).
  - `Lock_SecondAcquire_WaitsUntilReleased`; `TryAcquire_Held_ReturnsNull`.
  - `CacheRoot_CreatedWithMode0700`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Checkpoint.**

### Task 6: Snapshot extraction, guards and `CheckoutAsync`

**Files:**
- Create: `backend/Src/TimeOps.Sources/SourceSnapshot.cs`, `Snapshots/SnapshotExtractor.cs`, `Snapshots/OwnerFile.cs`
- Modify: `backend/Src/TimeOps.Sources/GitSources.cs` (`CheckoutAsync`)
- Test: `backend/Tests/TimeOps.Sources.Tests/CheckoutTests.cs`, `SnapshotExtractorTests.cs`

**Interfaces:**
- Consumes: `RepositoryCache`, `RepositoryLock`, `CacheLayout`, `GitRunner.RunPipedAsync`.
- Produces:
  - `public sealed class SourceSnapshot : IAsyncDisposable { string RootPath; SourceCommit Commit; int FileCount; long TotalBytes; }` — `DisposeAsync` deletes the work dir, idempotent.
  - `public sealed record SourceCommit(string Sha, string Author, DateTime CommittedAt, string Subject)` (`Subject` ≤ 200 chars).
  - `internal sealed class SnapshotExtractor(SourcesOptions o) { Task<(int Files, long Bytes)> ExtractAsync(Stream tar, string srcRoot, string rootPath, CancellationToken ct); }`
  - `internal static class OwnerFile { static Task WriteAsync(string workDir, WorkOwner o, DateTime createdAt, CancellationToken ct); static Task<(WorkOwner Owner, DateTime CreatedAt)?> TryReadAsync(string workDir, CancellationToken ct); }`

`CheckoutAsync` order: guard → version → validate options (`Submodules`/`Lfs`/`HistoryDepth` set → `NotSupported`) → `NormalizeSubPath` → work dir exists → `InvalidInput` → create work dir + `.owner` → acquire lock → `EnsureCommitAsync` → `git cat-file -e <sha>:<SubPath>` (missing → `PathNotFound`) → `git archive --format=tar <sha> [-- <SubPath>]` piped to extractor → `git log -1 --format=%an%x00%cI%x00%s <sha>` → update `.timeops` `LastUsedAt` → release lock. Any exception or cancellation: delete work dir, rethrow.

Extractor rules (spec "Snapshot (extract) and guards"): path inside `src/`; directories and regular files written (0644, 0755 if any execute bit in the tar mode); symlink target resolved from the link's directory must stay inside `RootPath` else `UnsafeContent` naming the link ("points outside the source path"); hard link / char / block / FIFO → `UnsafeContent`; counters checked before writing each entry → `LimitExceeded` (`MaxFiles`, `MaxFileBytes`, `MaxSnapshotBytes`); `pax_global_header` entries skipped.

- [ ] **Step 1: Write failing tests:**
  - `Checkout_WholeRepo_ExtractsFilesAndCommitInfo` (no `.git` in `RootPath`).
  - `Checkout_SubPath_RootPathIsSubdirectory`; `Checkout_MissingSubPath_ThrowsPathNotFound`.
  - `Checkout_SymlinkInside_Kept`; `Checkout_SymlinkToSibling_ThrowsUnsafeContent` (`charts/app/common -> ../common` with `SubPath = charts/app`); `Checkout_SymlinkAbsolute_ThrowsUnsafeContent`.
  - Extractor unit tests on hand-built tars (`TarWriter`): `Extract_DotDotPath_ThrowsUnsafeContent`, `Extract_HardLink_ThrowsUnsafeContent`, `Extract_Fifo_ThrowsUnsafeContent`, `Extract_TooManyFiles_ThrowsLimitExceeded`, `Extract_FileTooLarge_ThrowsLimitExceeded`, `Extract_SnapshotTooLarge_ThrowsLimitExceeded`, `Extract_ExecutableBit_Mode0755`.
  - `Checkout_LimitExceeded_DeletesWorkDir`.
  - `Checkout_SpacesAndUnicodeNames_Unchanged` (Review Focus 5).
  - `Checkout_Cancelled_NoWorkDirAndLockReleased` (cancel from FakeGit sleeping in `archive`; next checkout succeeds) (Review Focus 4).
  - `Checkout_SameOwnerTwice_ThrowsInvalidInput`; `Checkout_SubmodulesRequested_ThrowsNotSupported`.
  - `Checkout_TwoParallelSameRepo_FetchOnce` (FakeGit log has one `fetch`).
  - `Dispose_DeletesWorkDir_Idempotent`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Checkpoint.**

### Task 7: Token over smart HTTP (end to end)

**Files:**
- Create: `backend/Tests/TimeOps.Sources.Tests/Support/HttpGitServer.cs` — `HttpListener` on `http://127.0.0.1:<free port>/`, runs `$(git --exec-path)/git-http-backend` as CGI (`GIT_PROJECT_ROOT`, `GIT_HTTP_EXPORT_ALL=1`, `REQUEST_METHOD`, `PATH_INFO`, `QUERY_STRING`, `CONTENT_TYPE`, `GIT_PROTOCOL` from header; request body to stdin; parse CGI headers from stdout), answers 401 + `WWW-Authenticate: Basic` unless `Authorization` equals the expected value.
- Test: `backend/Tests/TimeOps.Sources.Tests/TokenTests.cs`

**Interfaces:**
- Consumes: `GitSources` (Tasks 4–6), `AllowedSchemes = ["http"]` for this server.
- Produces: nothing for later tasks.

- [ ] **Step 1: Write tests:** `Resolve_RightToken_Succeeds`; `Checkout_RightToken_Succeeds`; `Resolve_WrongToken_ThrowsAuthenticationFailed`; `Resolve_NoToken_ThrowsAuthenticationFailed`; `TokenNeverLeaks` — after a wrong-token failure and a successful checkout: token absent from the exception message, from every file under `CacheDirectory` (byte search, also base64 form), from the FakeGit argument log.
- [ ] **Step 2: Run** → FAIL first only if a bug exists; if all pass at once, break the header scope temporarily to see `TokenNeverLeaks`/auth tests fail, then restore.
- [ ] **Step 3: Fix** whatever the tests expose.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Checkpoint.**

### Task 8: Cleanup (`ISourceCache`)

**Files:**
- Create: `backend/Src/TimeOps.Sources/ISourceCache.cs`, `Cache/CachePruner.cs`
- Modify: `backend/Src/TimeOps.Sources/GitSources.cs` (implements `ISourceCache`, delegates to `CachePruner`)
- Test: `backend/Tests/TimeOps.Sources.Tests/PruneTests.cs`

**Interfaces:**
- Consumes: `CacheLayout`, `RepositoryLock`, `OwnerFile`, `CacheEntryInfo`, `GitRunner`.
- Produces:
  - `public interface ISourceCache { Task<PruneResult> PruneAsync(Func<WorkOwner, CancellationToken, Task<bool>> isOwnerActive, CancellationToken ct); Task RemoveAsync(SourceLocation source, CancellationToken ct); Task RemoveScopeAsync(string cacheScope, CancellationToken ct); }` (the scope is inside `SourceLocation`, so `RemoveAsync` takes only the location).
  - `public sealed record PruneResult(int WorkDirsDeleted, int ReposEvicted, int ReposSkippedLocked, long BytesFreed)`.

Rules (spec "Cleanup"): work dir deleted when owner inactive, or `createdAt` older than `MaxWorkAgeHours`, or `.owner` unreadable; repos evicted when `LastUsedAt` older than `CacheMaxAgeDays`, then LRU while total > `CacheMaxBytes`; locked → skipped and counted; kept repos with `LastGcAt` null or > 1 day → `git gc --prune=now --quiet`, `LastGcAt` updated. `RemoveScopeAsync` reads each `.timeops` and deletes entries of that scope (waits for the lock).

- [ ] **Step 1: Write failing tests** (fake `TimeProvider`): `Prune_InactiveOwner_DeletesWorkDir`; `Prune_ActiveOwner_Keeps`; `Prune_ActiveButOlderThanMaxAge_Deletes`; `Prune_NoOwnerFile_Deletes`; `Prune_RepoUnusedTooLong_Evicts`; `Prune_OverSizeCap_EvictsLeastRecentlyUsed`; `Prune_LockedRepo_SkippedAndCounted`; `Prune_KeptRepo_RunsGcOncePerDay` (FakeGit log); `RemoveScope_DeletesOnlyThatScope`; `Remove_DeletesEntry`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS; full suite `dotnet test --solution TimeOps.slnx` → PASS.
- [ ] **Step 5: Checkpoint.**

### Task 9: Conventions and planning docs

**Files:**
- Modify: `AGENTS.md` (layout line `Src/TimeOps.Sources  source engine (git fetch, cache, snapshots); no DB`; dependency diagram `Provisioning, Kubernetes, Sources ◀── Application`; boundary bullet like the Kubernetes one; "Details:" line adds `.claude/rules/sources.md`; keep < 200 lines)
- Create: `.claude/rules/sources.md` (paths frontmatter like `kubernetes.md` if it has one; boundary, Linux/macOS only + Windows note, git environment table, cache layout, guards, cleanup, tests)
- Modify: `docs/application-delivery.md` "Order" items 3 and 5: item 5 becomes three steps (engine — built; connection; deploy from Git) then phases (SSH key + GitHub App + private Helm/OCI credentials; Kustomize + private Helm dependencies + values from another repository); item 3 points to the shared credential model of the connection step
- Modify: `docs/roadmap.md` section 1 ("Service that clones the repo…", `IGitSourceProvider`, LibGit2Sharp in the Infra row): git CLI + `TimeOps.Sources`; CI note (snapshot as BuildKit `--local context`, buildkitd never clones); desktop section: "Windows support for the whole app (Sources, helm renderer `UnixCreateMode`, …)"

- [ ] **Step 1: Edit the files.**
- [ ] **Step 2: Verify** `wc -l AGENTS.md` < 200; `grep -n "LibGit2Sharp" docs/roadmap.md AGENTS.md` shows only intentional mentions ("rejected").
- [ ] **Step 3: Run the `convention-reviewer` agent** on the change; fix findings.
- [ ] **Step 4: Final** `dotnet build TimeOps.slnx` (0 warnings) and `dotnet test --solution TimeOps.slnx` → PASS.
- [ ] **Step 5: Checkpoint** — report to the user; no commit.
