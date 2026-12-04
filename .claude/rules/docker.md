---
paths:
  - "backend/Src/TimeOps.Docker/**"
  - "backend/Src/TimeOps.Infra/Docker/**"
  - "backend/Src/TimeOps.Infra/Services/Docker/**"
  - "backend/Src/TimeOps.Application/Features/Docker/**"
  - "backend/Tests/TimeOps.Docker.Tests/**"
---

# Docker engine rules

Design: `docs/superpowers/specs/2026-12-04-docker-target-design.md`; API: `docs/api/docker.md`.

## Boundary

- `TimeOps.Docker` references **no** TimeOps project (not Provisioning), no EF Core, no ASP.NET, no NuGet package.
- It persists nothing and reaches a host only through `IDockerShell`; Infra implements it over the server's SSH.NET
  session with the pinned host key (`Infra/Docker/DockerHostSessions`).
- **Agentless** (AGENTS.md "Decisions"): nothing is installed on the host; state is pulled (`compose ps`) after a run
  and on "Refresh", never pushed by an agent and never polled by a worker.

## Remote commands

- The command line is always `DockerScripts.Runner` (no value in it). The script travels on stdin into a private temp
  file, like the provisioning engine's.
- Every value (project name, compose file, wait seconds) is a base64-encoded variable assignment at the top of the
  script (`DockerScripts.Build`); the compose file stays base64 until `printf … | base64 -d` writes or pipes it, so the
  remote shell never parses it. Scripts are constants; never interpolate a value into one.
- The daemon is reached as `docker`, else `sudo -n docker` (never a password prompt). Missing docker / daemon access /
  compose plugin map to fixed exit codes and messages (`DockerFailure`).
- Project files live in `$HOME/.timeops/docker/<project>/compose.yaml` (directory 700, file 600, temp file + rename).
  Uninstall is `compose down --remove-orphans`: volumes and the directory are kept (they may hold data).
- A project of the same name not started from TimeOps' file is never taken over (`EnsureOwnedAsync`).
- Plan output is `compose config --services` / `--images` only (the resolved config may show values), plus the
  changes of `compose --dry-run up -d --remove-orphans` (`DockerClient.ParsePlan`: progress verbs per object, strongest
  action wins; compose's own dry-run lines are not logged, one summary line per change is). Apply runs the same dry run
  before writing, so every apply records its changes.
- Every command has a timeout and the run's `CancellationToken`.

## Runs

- `DockerAppRunExecutionService` (Infra) runs the run's snapshot; locks: one active run per Docker host (filtered
  unique index `ux_docker_application_runs_active_host`) plus the provisioning cross-check both ways
  (`DOCKER_APP_SERVER_BUSY` / `RUN_DOCKER_BUSY`). Worker: `DockerAppRunWorker` (`LeasedRunWorker`).
- The compose file is `ISecretProtector` ciphertext (purpose `docker-compose`) on the application and on each run;
  decrypted in memory for the response and the script only; TimeOps never logs it. Docker's own output (run log,
  the last stderr line in a failure message) is stored as is and may quote a line of the file.

## Tests

- Engine tests run the real scripts in a local `sh` with a fake `docker` (and a failing `sudo`) first on the `PATH`
  (`LocalDockerHost`); no Docker, no SSH, no network. `RealDockerTests` runs the same scripts against the machine's
  Docker when `TIMEOPS_DOCKER_E2E=1` (pulls `nginx:alpine`; run it after changing a script).
- Integration tests (`DockerApiFactory`) answer the scripts with `FakeDockerDaemon` through
  `FakeSshConnector.ProfileRunner`.
