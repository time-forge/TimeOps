# Builds engine Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A standalone engine `TimeOps.Builds` that builds a Docker image from a local directory with BuildKit, through an `IBuildShell`.

**Architecture:** BCL-only class library (no TimeOps project, no NuGet). The context is packed into a temp tar.gz with
`.dockerignore` applied, sent on stdin after a constant-body script; a constant runner on the host splits the two and
runs `docker buildx build ... -`. Tests run the same script in a local `sh` against a fake `docker`, and opt-in against
the real local Docker.

**Tech Stack:** .NET 10, `System.Formats.Tar`, `System.IO.Compression`, `System.Text.Json`; xunit v3.

**Spec:** `docs/superpowers/specs/2026-12-12-builds-engine-design.md`

## Global Constraints

- Boundary: no TimeOps project, no EF, no ASP.NET, no NuGet in `TimeOps.Builds`.
- No value in a command line or interpolated into a script: base64 assignments at the top, lists decoded by the script.
- Secrets only as files on the host (mode 600), masked in every log line and error message.
- No magic strings: variable names, exit codes, markers as constants.
- No commits: changes stay uncommitted for the user's review.

## Review Focus

- A secret value containing quotes, `$`, newlines → reaches the build unchanged, never appears in argv or the log.
- A `.dockerignore` excluding `*` with `!src` → only `src/**` and the Dockerfile are packed.
- `../Dockerfile` or an absolute Dockerfile path → `InvalidRequest` before any shell call.
- No buildx on the host → `BuildxMissing`; docker only through sudo → the build runs with `sudo -n docker`.
- Cancel during a build → the shell process ends, temp files on both sides removed.

---

### Task 1: Project, contract, validation

**Files:** `Src/TimeOps.Builds/TimeOps.Builds.csproj`, `IBuildShell.cs`, `BuildRequest.cs`, `BuildModels.cs`,
`BuildRequestValidator.cs`; `Tests/TimeOps.Builds.Tests/TimeOps.Builds.Tests.csproj`, `BuildRequestValidatorTests.cs`;
`TimeOps.slnx` (+2 projects).

- [ ] Contract types per spec (`BuildRequest`, `BuildOutput`, `RegistryLogin`, `BuildResult`, `BuildLogLine`,
      `BuilderVersions`, `BuildFailure`, `BuildException`).
- [ ] Validator: every rule of the spec's "Validation" paragraph, one test each (valid + invalid).

### Task 2: Context archive and `.dockerignore`

**Files:** `DockerIgnore.cs`, `ContextArchive.cs`; tests `DockerIgnoreTests.cs`, `ContextArchiveTests.cs`.

- [ ] `DockerIgnore.Parse(text)` / `IsExcluded(relativePath)`: comments, blank lines, leading `/`, `*`, `?`, `**`,
      `!`, last match wins, parent-directory match.
- [ ] `ContextArchive.CreateAsync(dir, dockerfile, maxBytes, ct)` → temp `.tar.gz` path + uncompressed size; Dockerfile
      always kept; symlinks as link entries; over the limit → `ContextTooLarge`.

### Task 3: Script, runner, masking, builder

**Files:** `BuildScripts.cs`, `SecretMask.cs`, `ImageBuilder.cs`; tests `Support/FakeDockerHost.cs`,
`ImageBuilderTests.cs`, `SecretMaskTests.cs`.

- [ ] `BuildScripts.Runner` (length-prefixed stdin), `Build(body, variables)`, bodies `Check` and `Build`.
- [ ] `ImageBuilder.CheckAsync`, `BuildAsync`: validate → archive → stdin file (header + script + archive) → run →
      parse `timeops_iid` and the push digest line → result; exit codes → failures; timeout → `TimedOut`; temp files deleted.
- [ ] Fake host tests: argv, context received, secret files, sudo fallback, buildx missing, failure line masked.

### Task 4: Real Docker tests

**Files:** `Tests/TimeOps.Builds.Tests/RealDockerBuildTests.cs`, `Fixtures/` (written by the test into a temp dir).

- [ ] Opt-in `TIMEOPS_BUILDS_E2E=1`: build with build arg + secret (image exists, secret not in log / image), broken
      Dockerfile → `Failed`, cancellation; images removed.
- [ ] Run the unit suite and the E2E suite; `dotnet build TimeOps.slnx` without warnings.
