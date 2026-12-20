---
paths:
  - "backend/Src/TimeOps.Builds/**"
  - "backend/Src/TimeOps.Infra/Builds/**"
  - "backend/Src/TimeOps.Infra/Services/Builds/**"
  - "backend/Src/TimeOps.Application/Features/Builds/**"
  - "backend/Src/TimeOps.Api/Endpoints/BuildEndpoints.cs"
  - "backend/Src/TimeOps.Api/Hubs/BuildsHub.cs"
  - "backend/Tests/TimeOps.Builds.Tests/**"
  - "backend/Tests/TimeOps.IntegrationTests/FeatureTests/BuildTest/**"
---

# Builds rules

Specs: `docs/superpowers/specs/2026-12-12-builds-engine-design.md` (engine), `2026-12-12-builds-design.md` (feature);
API: `docs/api/builds.md`.

## Engine (`TimeOps.Builds`)

- References **no** TimeOps project, no NuGet package (BCL only), no EF, no ASP.NET. Persists nothing.
- Reaches a host only through `IBuildShell`. The command is always the constant `BuildScripts.Runner`; every value
  (script, tag, Dockerfile path, build args, secrets, registry login) travels on stdin as `<script length>\n<script><context tar.gz>`,
  base64 inside the script. Never build a command line from user input.
- BuildKit through `docker buildx build` on the host's Docker (default docker driver). Never mount or forward
  `docker.sock`; never call the daemon over TCP.
- **Cancellation contract**: on timeout or cancel an `IBuildShell` sends `TERM` first (an SSH `signal` request), waits a
  few seconds, then closes the channel. Closing alone leaves docker (and secret files) running on the host. The script
  runs docker in the background, forwards INT/TERM/HUP to it and removes its work directory in an EXIT trap.
  The runner starts with `exec`: sshd runs it in the login shell, and dash (Debian's `/bin/sh`) does not replace itself
  with the last command of `-c`, so without it a signal reaches only that shell and the build goes on.
- Engine tests put no system directory on the PATH (`FakeDockerHost` links the tools the scripts need): a real docker on
  the test machine (CI runners have one) must never answer for the fake.
- **docker writes nothing into the work dir**: through `sudo -n docker` it runs as root, and the login user could not
  read or remove its files. No `--iidfile` / `--metadata-file` / `--config` on the build: always `--load`, the id from
  `image inspect`; push is a separate `docker push` with a private `--config` holding only the login (push only reads
  it). The host needs no setup beyond what the Docker host check accepts (`docker`, or `sudo -n docker`).
- Secrets: build secrets become files used with `--secret id=,src=`, never build args. `SecretMask` masks every secret (and the registry auth) in every line before it leaves
  the engine (minimum length 4, multi-line values line by line). `RegistryLogin.ToString` hides the password.
- Validation regexes end with `\z`, never `$` (`$` accepts a trailing newline). Limits: 100 build args, 100 secrets,
  values up to 64 KiB, context up to `MaxContextBytes` (default 2 GiB).
- `.dockerignore` follows the Go `filepath.Match` rules (`^` negates a class, `**`, `!` re-includes, last match wins).

## Feature (`Features/Builds`)

- **Ports only**: the feature reaches sources and hosts through `IBuildSources` and `IBuildHosts` (Application); Infra
  implements them with the existing features (`Infra/Builds`). Never inject another feature's repository or service
  into a Builds service: if Builds moves to an application of its own, the ports become HTTP clients and nothing else changes.
- Allowed besides the ports: runtime settings through `ISettingsService.GetBuilds()`, the workspace check (`IWorkspaceRepository`: the tenant root, not a feature) and the shared
  run infrastructure every run kind uses (`IRunLogBuffer`, `IRunCancellation`, `RunLogChunker`, `StepStatuses`,
  `AppRunRecords` step JSON, `ProvisioningOptions` lease / log limits, `LeasedRunWorker`).
- `IBuildSources.ResolveAsync` turns a revision into a commit without a checkout (pipelines fix every commit before the
  first build).
- `build_runs` / `build_run_logs` have `workspace_id` and **no FK** to repositories or hosts (name snapshots).
- One active build per Docker host (filtered unique index). Runs follow `.claude/rules/jobs.md` ("Build runs").
- Path builds read a directory on the TimeOps machine only inside `Builds:PathRoots` (host config, validated at
  startup; empty = refused). Symbolic links are resolved **before** the root check, and the context directory is
  checked again inside the resolved source root (a link must not lead out of it).
- Live log on the feature's own hub `/hubs/builds` (`BuildsHub`, `IBuildEvents`); line and step events reuse the run
  event names, status is `BuildStatus`.
- Every image TimeOps builds carries the labels of `BuildLabels` (the one place that names them: `io.timeops.build`,
  `io.timeops.workspace`, `io.timeops.source`, `org.opencontainers.image.revision`); labels are set only at build time
  and are never a secret or a build value. The engine takes any labels (`BuildRequest.Labels`: lower-case reverse-DNS
  keys, one-line values, at most 100) as `--label` arguments built from the script's base64 list.
- **Old images** (decided 2026-12-12): at the end of every successful build, step "Clean up images" keeps the
  `Builds:ImagesToKeep` (default 3, 0 = off) newest images of the same image name that carry this workspace's build
  labels, plus the image just built; only tags a successful build gave are candidates (`IBuildRunRepository.ListBuiltTagsAsync`:
  a tag a person added, like `:prod`, is never removed); older ones go with `docker rmi` without force, so one a container uses (running
  or stopped) is kept. `BuildImageRetention` is the one rule; the engine only lists (`ListImagesAsync`, label and
  reference filters) and removes (`RemoveImagesAsync`). A cleanup failure is a log line, never a failed build. Images
  of another workspace, without the labels or of another name are never listed, so never removed.
- Builds are not audited (as Docker application runs).
