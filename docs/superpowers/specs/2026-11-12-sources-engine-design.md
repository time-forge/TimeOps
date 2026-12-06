# Sources engine (design, 2026-11-12)

Step 1 of "Git source" (`docs/application-delivery.md`, Order item 5): a new engine project **`TimeOps.Sources`** that
fetches a Git repository at an exact commit and hands back a read-only snapshot on disk. It has no database and no
knowledge of workspaces, applications or credentials storage: callers pass a URL, already-decrypted credentials and a
revision; the engine returns a commit SHA and a directory.

Why an engine of its own, not part of `TimeOps.Kubernetes` or an `Infra/Git` adapter: three features need sources —
deploying charts / YAML from Git (now), building Docker images in CI (later: the snapshot is the BuildKit build
context) and provisioning profiles from Git (later). A separate project gives the same compiler-enforced boundary as
`TimeOps.Provisioning` and `TimeOps.Kubernetes`, is tested without a database, and is reused by the Api and the CLI.

How GitOps tools do the same job (reference, not copied): their repository service resolves the revision to a SHA, keeps a clone per
repository as a cache, checks out the SHA, renders, and records the SHA in the sync history. Credentials are per
repository or per URL prefix ("credential templates"); kinds are HTTPS username + token, SSH key, GitHub App, and
cloud identities.

## Steps of the whole feature (this spec = step 1)

| Step | Content | Spec |
|---|---|---|
| **1. Engine** | `TimeOps.Sources`: resolve, fetch, cache, snapshot, guards, cleanup; HTTPS public + token | this one |
| 2. Connection | `SourceRepository` (URL + encrypted credential, URL-prefix templates), migrations (SQLite + Postgres), API, Repositories page, Test connection (= `ResolveAsync`), cleanup worker | later |
| 3. Deploy from Git | "Fetch source" run step, `LocalPath` chart source in the renderer, value files from the repo, source kind detection (Helm / YAML directory), application form | later |

Later phases (SSH keys, GitHub App, private Helm / OCI credentials, Kustomize, private Helm dependencies, CI) are
planned in `docs/application-delivery.md` and `docs/roadmap.md`, not here. This spec only reserves the contract
fields they need.

## Goals and non-goals

Goals: any Git host over HTTPS (GitHub, GitLab, Bitbucket, Azure DevOps, Gitea, self-hosted), public or private with
a token; an exact, recorded commit per snapshot; no credential ever on a command line, in a URL, in a log or in an
error; a cache that cannot leak one tenant's private repository to another; nothing left on disk forever.

Non-goals (step 1): SSH, GitHub App, submodules, LFS, history depth, Kustomize / Helm detection, webhooks, polling,
pushing (the engine only reads).

Anti-goals: shelling out through `sh`; writing the token into `.git/config`, a credential helper or the OS keychain;
two snapshots sharing a working tree; a cache keyed only by URL.

## Boundary

- `TimeOps.Sources` references **no** TimeOps project, no EF Core, no ASP.NET. Allowed: CliWrap,
  `Microsoft.Extensions.*.Abstractions`; `System.Formats.Tar` (BCL).
- It never persists anything outside its own directory (`SourcesOptions.CacheDirectory`).
- Uses the **git CLI** through CliWrap (no shell), like `helm` in `TimeOps.Kubernetes`. LibGit2Sharp was considered
  and rejected: its released builds have no SSH and no shallow fetch by SHA. `git` must be installed on the host
  (Docker image later adds `git`); a missing binary is a clear error, as for helm. Minimum version **2.32**
  (`GIT_CONFIG_GLOBAL`), checked once on first use.
- Its own small value masker (it cannot use `TimeOps.Kubernetes.Secrets.ValueMask`).
- **Linux and macOS only** (decided 2026-11-12). On Windows every call throws `SourceException(NotSupported)` before
  touching disk. Windows support is a later, app-wide task for desktop packaging (symlinks, Windows-invalid file names,
  long paths, file modes, read-only pack files on delete, bundled MinGit, a Windows CI leg); the helm renderer has the
  same gap (`UnixCreateMode` in `HelmTemplateRenderer`). Recorded in `docs/roadmap.md` and `.claude/rules/sources.md`.

## Contract

```csharp
public interface ISourceFetcher
{
    /// Revision (branch, tag, HEAD, full SHA) → commit SHA. Touches the network (ls-remote), not the cache.
    Task<ResolvedRevision> ResolveAsync(SourceLocation source, SourceCredentials credentials, string revision, CancellationToken ct);

    /// Fetches the commit into the cache (if missing) and extracts it into a new work directory.
    Task<SourceSnapshot> CheckoutAsync(SourceLocation source, SourceCredentials credentials, ResolvedRevision revision,
        CheckoutOptions options, WorkOwner owner, CancellationToken ct);
}

public interface ISourceCache
{
    /// Deletes abandoned work directories and evicts cache entries (see "Cleanup").
    Task<PruneResult> PruneAsync(Func<WorkOwner, CancellationToken, Task<bool>> isOwnerActive, CancellationToken ct);
    Task RemoveAsync(SourceLocation source, CancellationToken ct);                      // repository deleted (scope is in the location)
    Task RemoveScopeAsync(string cacheScope, CancellationToken ct);                      // workspace deleted
}
```

Types:

| Type | Content |
|---|---|
| `SourceLocation` | Created only by `SourceLocation.Parse(url, cacheScope, options)`: absolute URL whose scheme is in `SourcesOptions.AllowedSchemes` (default `https`); no user info, query or fragment; length ≤ 500. `NormalizedUrl` (lowercase scheme + host, no trailing `/` or `.git`) and `CacheScope` (opaque, non-empty, caller-chosen: the workspace id) form the cache key |
| `SourceCredentials` | `None` or `HttpsToken(Username, Token)`. `Username` may be empty: then a default by host (`x-access-token` for github.com, `oauth2` for gitlab.com, `x-token-auth` for bitbucket.org, otherwise `git`). `ToString()` never shows the token. Later: `SshKey(PrivateKey, Passphrase, KnownHosts)` |
| `ResolvedRevision` | `Sha` (40 hex; 64 accepted for SHA-256 repositories), `Ref` (`refs/heads/main`, `refs/tags/v1`, null when a SHA was given) |
| `CheckoutOptions` | `SubPath` (null = whole repository), `Submodules`, `Lfs`, `HistoryDepth`. Step 1: the last three must be off / null, otherwise `NotSupported` |
| `WorkOwner` | `Kind` (`[a-z0-9-]`, ≤ 30: `app-run`, later `build-job`) + `Id` (`Guid`) |
| `SourceSnapshot` | `IAsyncDisposable`: `RootPath` (the extracted `SubPath`, or the repository root), `Commit` (`Sha`, `Author`, `CommittedAt` UTC, `Subject`), `FileCount`, `TotalBytes`. Dispose deletes the work directory |
| `SourceException` | `Kind` + message without secrets. Kinds: `InvalidInput`, `GitMissing`, `AuthenticationFailed`, `RepositoryNotFound`, `RevisionNotFound`, `AmbiguousRevision`, `PathNotFound`, `Unreachable`, `TimedOut`, `LimitExceeded`, `UnsafeContent`, `NotSupported`, `Failed` |

Callers map kinds to their own error codes (step 2 / 3); the engine has no HTTP or `AppError` knowledge.

## Resolve

- A full SHA is returned as is (no network, `Ref` null); short SHAs are refused (`InvalidInput`): they are ambiguous
  over time. Step 2's "Test connection" therefore resolves `HEAD`, never a SHA.
- `ResolvedRevision` can also be rebuilt by a caller from what a run recorded (`Sha` + `Ref`), so "Run again" checks out
  the same commit (`Ref` is informational; fetching uses the SHA).
- `HEAD` resolves through `git ls-remote --symref`: `Ref` is the branch `HEAD` points to (`refs/heads/main`), so history
  shows a real branch.
- Otherwise `git ls-remote <url>` once and match in this order: `HEAD`, `refs/heads/<rev>`, `refs/tags/<rev>`
  (annotated tags peeled through `^{}`), a full ref (`refs/...`) as written. A name that is both a branch and a tag →
  `AmbiguousRevision` (the user writes `refs/heads/x` or `refs/tags/x`). No match → `RevisionNotFound`.
- Revision input: ≤ 255 characters, no leading `-`, no whitespace or control characters, no `..`, `~`, `^`, `:`, `\`.

## Fetch and cache

Layout under `SourcesOptions.CacheDirectory`:

```
repos/<key>/          bare repository (git init --bare), key = first 32 hex of SHA-256(CacheScope + "\n" + NormalizedUrl)
repos/<key>/.timeops  JSON: normalized URL, scope, lastUsedAt, lastGcAt (for cleanup; never credentials)
repos/<key>.lock      lock file (exclusive FileStream), next to the repository
work/<kind>-<id>/     one snapshot: .owner (JSON: kind, id, createdAt) + src/
```

- The scope in the key means a private repository fetched with workspace A's token is never served to workspace B.
- One fetch per repository at a time: an in-process `SemaphoreSlim` per key **and** the lock file (two CLI processes may
  share the cache). The lock is held for fetch + extract; waiting is bounded by the command timeout.
- If the commit is already in the cache (`git cat-file -e <sha>^{commit}`), no network call. Otherwise
  `git fetch --depth 1 --no-tags <url> <sha>`. If that fails for any reason other than authentication or network,
  fetch every branch and tag without `--depth` once (`+refs/heads/*:refs/remotes/origin/*`, tags) and require the SHA;
  else `RevisionNotFound`. Same two steps as GitOps repository services. Whether a server serves an arbitrary SHA is the
  server's setting (`uploadpack.allowReachableSHA1InWant`); GitHub, GitLab, Bitbucket and Azure DevOps do (protocol
  v2), so the full fetch is the rare path. Fetching only the branch is not enough: a rollback SHA is no longer its tip.
- A cache entry that is corrupt (fetch or `cat-file` fails with a repository error) is deleted and fetched once more.

## Running git

Every git process gets a fixed, isolated environment; nothing comes from the user's or system's git configuration:

| Setting | Why |
|---|---|
| `GIT_CONFIG_NOSYSTEM=1`, `GIT_CONFIG_GLOBAL=<empty file in the cache dir>` | No `insteadOf` rewrites, helpers, hooks paths or proxies from the machine |
| `GIT_TERMINAL_PROMPT=0`, `GIT_ASKPASS` / `SSH_ASKPASS` unset, `credential.helper=` (empty) | Never prompts, never asks or stores in the OS keychain |
| `GIT_ALLOW_PROTOCOL=<AllowedSchemes>` | Only the allowed transports (no `file`, `ext`, `ssh` in production; tests add `file`) |
| Token: `GIT_CONFIG_COUNT/KEY/VALUE` with `http.<scheme>://<host>/.extraHeader = Authorization: Basic base64(user:token)` | Never on the command line, in the URL or in `.git/config`; scoped to the repository's host |
| `http.followRedirects=initial` (git default, set explicitly) | A redirect after the first request cannot carry the header elsewhere |
| `LC_ALL=C` | Stable stderr for error classification |

- Arguments are a list (CliWrap), URLs and revisions are validated before use and never start with `-`.
- Each command has `SourcesOptions.CommandTimeoutSeconds` (default 120) linked with the caller's token; timeout →
  `TimedOut`, process killed.
- stderr is masked (token, `user:token`, its base64) before it is classified, shortened (2000 characters) or put into an
  exception. Classification by stderr: authentication (`Authentication failed`, `could not read Username`, HTTP
  401 / 403), not found (`Repository not found`, `not found`, 404), network (`Could not resolve host`, `Connection
  refused`, `timed out`); otherwise `Failed`. Exact patterns are the builder's call, each covered by a test.

## Snapshot (extract) and guards

- `git archive --format=tar <sha> [-- <SubPath>]` streamed into `System.Formats.Tar.TarReader` and written under
  `work/<kind>-<id>/src/`, entry by entry. No working tree, no `.git` in the snapshot; two snapshots of one repository
  never share files.
- `SubPath`: relative, `/`-separated, no `.`/`..` segments, no leading `/`, ≤ 500 characters. Missing in the commit →
  `PathNotFound`. `RootPath` = `src/<SubPath>`.
- Per entry: the normalized path must stay inside `src/` (else `UnsafeContent`); regular files and directories are
  written; **symlinks** are written only if their target, resolved from the link's directory, stays inside `RootPath`
  (else `UnsafeContent`, naming the link: "points outside the source path"). Only `SubPath` is extracted, so a link to
  a sibling folder of the repository (`charts/app/common -> ../common`) is refused rather than left dangling; limits
  count only the extracted part (monorepos stay within them). Whole-repository extraction for such links: later, if
  users need it; hard links, devices and FIFOs → `UnsafeContent`. File modes: files 0644 (0755 if executable
  in Git), directories 0755.
- Limits (`SourcesOptions`): `MaxFiles` (default 20 000), `MaxFileBytes` (default 50 MiB), `MaxSnapshotBytes`
  (default 256 MiB) → `LimitExceeded`; extraction stops at the first breach and the work directory is deleted.
- Commit metadata from `git log -1 --format=...` on the bare repository (author name, committer date UTC, subject ≤ 200
  characters).
- A work directory that already exists for the same owner → `InvalidInput` (one snapshot per owner at a time).

## Cleanup

Three levels:

1. **Per snapshot**: `DisposeAsync` deletes `work/<kind>-<id>/` (success, failure or cancellation; callers use
   `await using`).
2. **Abandoned work directories** (process killed): `PruneAsync` deletes every `work/*` whose owner the caller reports
   inactive (`isOwnerActive`: in step 2 the worker answers from the run table), or that is older than
   `MaxWorkAgeHours` (default 24) whatever the answer, or that has no readable `.owner`.
3. **Cache entries**: `PruneAsync` evicts repositories unused for `CacheMaxAgeDays` (default 7), then, while the total
   size exceeds `CacheMaxBytes` (default 5 GiB), the least recently used. Entries whose lock is held are skipped.
   Kept entries not garbage-collected for a day get `git gc --prune=now --quiet`. `RemoveAsync` / `RemoveScopeAsync`
   delete on request (repository or workspace deleted), waiting for the lock.

Who calls `PruneAsync` (step 2): the Api through an hourly worker and once at startup; the CLI at the start of every
command that uses sources, plus `timeops cache prune`.

## Options

`SourcesOptions` (section `Sources`, bound and validated by the host with `ValidateOnStart`): `GitPath` (default
`git`, looked up on `PATH`, never downloaded), `CacheDirectory` (required; host default: Api `<data dir>/sources`,
CLI `~/.timeops/sources`, chosen in step 2), `CommandTimeoutSeconds` (5–900, default 120), `AllowedSchemes` (default
`[https]`; `http` and `file` only for tests or an explicit opt-in), `MaxFiles`, `MaxFileBytes`, `MaxSnapshotBytes`,
`MaxWorkAgeHours`, `CacheMaxAgeDays`, `CacheMaxBytes`. The cache directory is created with mode 0700.

## Tests (`Tests/TimeOps.Sources.Tests`, xunit v3)

No network. Requires `git` on the test machine (CI images have it).

- **Fixtures** built per test with git itself: a repository with commits, a branch, a lightweight and an annotated
  tag, a branch and a tag with the same name, a subdirectory chart, a symlink inside and one escaping, a large file.
- **Resolve**: HEAD, branch, tag (peeled), full ref, full SHA without network, short SHA refused, ambiguous, missing,
  invalid input (`-x`, `a..b`).
- **Checkout**: whole repo and `SubPath`; commit metadata; second checkout of a cached commit does no fetch (counted
  via a fake `GitPath` wrapper script or log of commands); new commit on the branch → fetched; server refusing SHA
  fetch → ref fallback; corrupt cache → refetched; limits; every `UnsafeContent` case; missing `SubPath`.
- **Isolation**: same URL, two scopes → two cache entries; a global git config with `insteadOf` and a credential
  helper has no effect.
- **Token**: a smart-HTTP server in the test (`HttpListener` + `git http-backend` as CGI) that requires
  `Authorization`: right token works, wrong token → `AuthenticationFailed`, no token → `AuthenticationFailed`; the
  token appears in no exception message, no `ToString()`, and nowhere under the cache directory.
- **Errors**: missing git binary → `GitMissing`; unreachable host → `Unreachable`; timeout (fake slow git) →
  `TimedOut`.
- **Concurrency and cleanup**: two parallel checkouts of one repository fetch once; dispose deletes the work dir;
  prune deletes inactive / old / owner-less work dirs, keeps active ones, evicts by age and by size, skips locked
  entries; `RemoveScopeAsync`.

## Documentation in the same change

- `AGENTS.md`: layout entry, dependency rule (`Provisioning, Kubernetes, Sources ◀── Application`), engine boundary
  line; new `.claude/rules/sources.md` (boundary, git environment table, cache layout, guards, cleanup).
- `TimeOps.slnx`: the two new projects; `Directory.Packages.props`: no new package expected.
- `docs/application-delivery.md` Order items 3 and 5 rewritten as the phases agreed (step 1–3 here; then SSH key,
  GitHub App, private Helm / OCI credentials; then Kustomize, private Helm dependencies, values from another
  repository); `docs/roadmap.md` section 1: git CLI + `TimeOps.Sources` instead of LibGit2Sharp + `Infra/Git`, and the
  CI note (snapshot as BuildKit context; buildkitd never clones, so tokens never reach it).

## Left to the builder

Internal class split, exact stderr patterns, how tests count network calls, `PruneResult` fields, the `http-backend`
test server details, and the order of work inside the plan.
