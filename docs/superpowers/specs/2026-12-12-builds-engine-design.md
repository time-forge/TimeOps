# Builds engine (design, 2026-12-12)

Step 1 of "Builds" (`docs/roadmap.md` §2): a new engine project **`TimeOps.Builds`** that builds a Docker image from a
directory with a Dockerfile, using **BuildKit**. It has no database and no knowledge of workspaces, repositories,
registries storage or runs: callers pass a directory, a tag and already-decrypted values; the engine returns the image
id (and digest when pushed) and streams the build log.

Why an engine of its own: the build logic (context packing, `.dockerignore`, fixed build script, secret masking, result
parsing) is the same whoever calls it (Api run, CLI, a later Kubernetes builder) and wherever the directory comes from
(a `SourceSnapshot` of `TimeOps.Sources`, a mounted volume, a test fixture). A separate project gives the same
compiler-enforced boundary as `TimeOps.Docker` and `TimeOps.Sources` and is tested without a database.

## Tool choice

BuildKit only (decided 2026-12-11). On a Docker host it is the BuildKit inside Docker (`docker buildx build`, Engine ≥ 23,
default `docker` driver), so nothing is installed on the host. Rejected: Buildah / Podman (a second engine, no
client–server model, no `# syntax=` frontends), Kaniko (archived), img (abandoned), Buildpacks (heavy builders),
Nixpacks (superseded by Railpack), hosted builders (not self-hosted), Docker.DotNet (legacy builder). Railpack, a
BuildKit frontend, is the later "no Dockerfile" option and needs no other tool.

## Steps of the whole feature (this spec = step 1)

| Step | Content | Spec |
|---|---|---|
| **1. Engine** | `TimeOps.Builds`: request validation, context archive + `.dockerignore`, fixed build script over `IBuildShell`, log masking, result; tests on a fake and on the local Docker | this one |
| 2. Build runs | `BuildRun` (owner + lease, log, history), Infra `IBuildShell` over the server's SSH session, API, Builds page; source = a Repository snapshot | later |
| 3. Registries | `registry` credential kind, push, pull on other hosts, registry cache | later |
| 4. Kubernetes | rootless buildkitd in the cluster + `buildctl` (bundled like helm) | later |

Later (webhooks, Railpack, multi-platform, SBOM / provenance, scanning) is planned in `docs/roadmap.md`, not here.

## Goals and non-goals

Goals: any Dockerfile build on a host that has Docker with buildx; the context comes from any local directory; build
secrets that never reach a command line, an image layer or a log; the log line by line as it comes; load into the
host's Docker (default) or push with a registry login; a timeout and cancellation that stop the build.

Non-goals (step 1): runs, storage, UI, cloning, Kubernetes, multi-platform, registry cache export, SBOM / provenance.

Anti-goals: a helper container that mounts `docker.sock`; a value interpolated into a script or a command line; secrets
as build args; a context copied to the host and left there.

## Boundary

- `TimeOps.Builds` references **no** TimeOps project (not `TimeOps.Docker`), no EF Core, no ASP.NET, **no NuGet
  package** (BCL only: `System.Formats.Tar`, `System.IO.Compression`, `System.Text.Json`).
- It persists nothing; temp files it writes on the TimeOps side are deleted before `BuildAsync` returns.
- It reaches a host only through `IBuildShell` (same shape as `IDockerShell`, but stdin is a byte stream). Step 2's
  Infra adapter runs it over the server's SSH.NET session with the pinned host key; the tests run it in a local `sh`.
- Linux and macOS only (the hosts it talks to; the TimeOps side only packs files).

## Contract

```csharp
public interface IBuildShell
{
    /// Runs command, copies stdin to it (then end of input), reports each output line (true = stderr), returns the exit code.
    Task<int> RunAsync(string command, Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct);
}

public sealed class ImageBuilder(IBuildShell shell)
{
    Task<BuilderVersions> CheckAsync(TimeSpan timeout, CancellationToken ct);          // docker + buildx versions, sudo
    Task<BuildResult> BuildAsync(BuildRequest request, Action<BuildLogLine> onLog, CancellationToken ct);
}

public sealed record BuildRequest(string ContextPath, string ImageTag)
{
    string DockerfilePath = "Dockerfile";             // relative to the context, no "..", must exist
    string? Target; string? Platform;                // stage name; one platform ("linux/amd64")
    IReadOnlyDictionary<string, string> BuildArgs;   // not secret (they end up in the image history)
    IReadOnlyDictionary<string, string> Secrets;     // RUN --mount=type=secret,id=<key>
    BuildOutput Output = Load;                       // Load into the host's Docker | Push to the registry
    RegistryLogin? Registry;                         // server, username, password: Push only
    bool NoCache; bool Pull;
    TimeSpan Timeout = 30 min; long MaxContextBytes = 2 GiB;
}

public sealed record BuildResult(string ImageId, string? Digest, TimeSpan Duration, long ContextBytes);
public sealed record BuildLogLine(string Text, bool IsError);
public sealed class BuildException(BuildFailure failure, string message) : Exception(message);
```

`BuildFailure`: `InvalidRequest`, `ContextTooLarge`, `DockerMissing`, `NoDaemonAccess`, `BuildxMissing`, `Failed`
(the build itself; message = last error line), `TimedOut`. Cancellation is an `OperationCanceledException`.

Validation (before any I/O on the host): context is an existing directory; Dockerfile path relative, no `..`, a file
inside the context; tag = a Docker reference (`[registry[:port]/]name[:tag]`, lower-case name, tag ≤ 128); target
`[A-Za-z0-9][A-Za-z0-9_.-]*`; platform `os/arch[/variant]`; build-arg names `[A-Za-z_][A-Za-z0-9_]*`; secret ids
`[A-Za-z0-9_.-]+`; at most 100 build args and 100 secrets, values ≤ 64 Ki characters; `Registry` only with `Push`
(host[:port], username without `:`, no line breaks); positive timeout and size limit. Patterns end with `\z`, never `$`
(.NET's `$` also matches before a final newline, which would add a line to the script's lists).

## How a build runs

One remote command, one stdin, nothing left on the host:

1. **Context archive** (TimeOps side): the directory is packed into a temp `tar.gz` (POSIX tar, symlinks kept as links,
   never followed). `.dockerignore` at the context root is applied while packing (Docker's rules: `*`, `?`, `**`,
   `!` exceptions, last match wins, a matched directory excludes its content); the Dockerfile is always kept. Over
   `MaxContextBytes` (uncompressed) → `ContextTooLarge` before anything is sent.
2. **Script** (constant body): values are base64 variable assignments at its top, like `DockerScripts.Build`. Lists
   (build args, secrets) are one base64 variable each, a line per entry `NAME base64(value)`; the script decodes them
   into argv (build args) or into files (secrets).
3. **Stdin** = `<script length>\n<script><context tar.gz>`. The command line is the constant `BuildScripts.Runner`:
   it reads the length, copies exactly that many bytes (`dd bs=1`) into a private temp file (`umask 077`) and `exec`s
   it with the file's path as `$1` (the script deletes it first); the rest of stdin stays for docker, which reads the
   context from `-`. `exec` makes a signal sent to the command land on the script itself.
4. **On the host** the script finds docker (`docker`, else `sudo -n docker`; never a password prompt), checks
   `buildx version`, makes a private work directory (removed on exit) and runs

   ```
   $D buildx build --progress=plain -f <dockerfile> -t <tag> [--target] [--platform]
      [--build-arg NAME=value]... [--label key=value]... [--secret id=<id>,src=$W/secret-<n>]... [--no-cache] [--pull] --load -
   $D image inspect --format '{{.Id}}' <tag>                       # printed as timeops_iid=<id>
   $D --config "$W/config" [-H <endpoint>] push <tag>              # Push only
   ```

   - Secrets are files (mode 600), never env vars or argv: they also work through `sudo`, which drops the environment.
   - Labels (`BuildRequest.Labels`, added 2026-12-12) travel as a base64 list like build args and become `--label`
     arguments; the Builds feature writes `BuildLabels` (build id, workspace, source, commit) on every image.
   - **docker writes nothing into the work dir** (changed 2026-12-12 after a real host): through `sudo -n docker` it
     runs as root, so an `--iidfile` could not be read (`Permission denied`: "no image id") and buildx state under a
     private `--config` could not be removed (a `/tmp/tmp.*` left per build). So the build always loads the image, its id
     comes from `image inspect`, and buildx keeps its state in the daemon user's own config. Nothing changes on the
     host's setup: no `docker` group, no sudoers entry beyond `sudo -n docker`.
   - Push is a second step, `docker push`, with a private `--config` dir holding only the registry login (`config.json`,
     written by the login user; push only reads it, so the work dir is still removed). That config dir drops the
     user's current Docker context, so the script reads its endpoint first (`docker context inspect`, which also
     reflects `DOCKER_HOST`) and passes it as `-H`. The image stays on the host too. The digest is the one `docker push`
     prints (`<tag>: digest: sha256:… size: N`). The login is not used by the build itself (private base images: later).
   - Builder selection (`docker buildx use`) may be inherited from the daemon user's config; TimeOps never changes it.
5. **Log**: every line goes to `onLog` after masking: each secret value (and the registry password) is replaced by
   `***`. The engine's own result lines are not logged.
6. **Errors**: fixed exit codes → `BuildFailure` (91 docker missing, 90 no daemon access, 97 buildx missing, 98 work
   dir); any other non-zero exit → `Failed` with the last line starting with `ERROR` (buildx's summary), else the last
   non-empty stderr line (masked).
7. **Timeout and cancellation** (the engine's own timer → `TimedOut`; the caller's token → `OperationCanceledException`).
   An SSH exec channel without a PTY gets **no signal when it is closed**, and docker has already read all of stdin, so
   closing alone would leave the build and its secret files on the host. Hence the `IBuildShell` contract: send `TERM`
   to the command first (SSH `signal` request, SSH.NET `SshCommand.CancelAsync`), wait a grace period, then close. The
   script runs docker in the background and `wait`s (a shell defers traps while a foreground child runs), so its INT /
   TERM / HUP traps run at once: they pass the signal to docker (sudo relays it), docker cancels the build in BuildKit,
   and the EXIT trap removes the work directory. Tested with TERM only (no process-tree kill), on the fake and on the
   real Docker.

## Testing

`backend/Tests/TimeOps.Builds.Tests` (xunit v3):

- Unit, no Docker: request validation; `.dockerignore` matching; archive content (ignored files out, Dockerfile in,
  symlink as link, size limit); the script run in a local `sh` against a fake `docker` that records its argv, stores
  the stdin context and writes the iid / metadata files (argv shape, secrets as files with their values, no secret in
  argv or log, sudo fallback, exit code mapping, masking).
- Real Docker, opt-in `TIMEOPS_BUILDS_E2E=1`: builds a fixture with a build arg and a secret, checks the image exists
  and the secret is neither in the log nor in the image, a broken Dockerfile → `Failed`, cancellation stops the build;
  removes the image at the end.

- Try by hand, opt-in `TIMEOPS_BUILDS_TRY_CONTEXT=<dir>` (`TryBuildTests`): builds any directory of your own
  (`TIMEOPS_BUILDS_TRY_TAG`, default `timeops-try:latest`; `TIMEOPS_BUILDS_TRY_DOCKERFILE`; `TIMEOPS_BUILDS_TRY_NO_CACHE=1`)
  and keeps the image.

Run: `~/.dotnet/dotnet test --project Tests/TimeOps.Builds.Tests` (from `backend/`); real Docker: prefix
`TIMEOPS_BUILDS_E2E=1`. To see the build log live, run the test binary directly:
`TIMEOPS_BUILDS_TRY_CONTEXT=<dir> Tests/TimeOps.Builds.Tests/bin/Debug/net10.0/TimeOps.Builds.Tests -class TimeOps.Builds.Tests.TryBuildTests -showliveoutput`.

## Not touched in step 1

Application, Infra, Api, database, frontend. Only the solution file gains the two projects. `AGENTS.md` (layout,
dependency rules), a `.claude/rules/builds.md` and `docs/roadmap.md` §2 are updated in step 2, when the engine is wired;
the rule file then carries the cancellation contract (step 7), the `\z` rule, and the masking limits (values under 4
characters and secrets printed in another encoding are not masked).
