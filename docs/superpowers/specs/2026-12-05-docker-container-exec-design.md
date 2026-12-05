# Docker container exec (shell) through the Docker API over SSH

Status: built (2026-12-05), spike passed (see "Spike results"). Follows the Docker target, templates and container
logs work of 2026-12-04/05.

## Goal

An interactive shell in a running container of a Docker host, in the browser: the same experience and the same security
model as the pod shell (`OpenPod`, `docs/api/terminal.md`). The Docker app page gets an **Exec** tab (Dockyard mockup);
later Docker host pages (containers, images) reuse the same pieces.

Not in scope: a container list / inspect / stats / events page, images (later, on the same transport), one-shot command
runs, file copy.

## Why the Docker API

SSH.NET (our SSH library) offers either a command without a terminal or an interactive login shell with one; it has no
"command with a PTY" (`ssh -t host cmd`). Options studied:

| Option | Real TTY + resize | Host shell in between | Effort | Verdict |
|---|---|---|---|---|
| 1. PTY login shell, then type a fixed `exec sh -c …docker exec -it…` line | yes | **yes**: `.bashrc` runs, the line may land in the shell history, a non-POSIX login shell (fish) or a failed line leaves the user on the host | low | rejected: weaker than the pod shell, redone once permissions exist |
| 2. Own SSH channel code (`pty-req` + `exec`) | yes | no | high (fork SSH.NET or another library) | rejected: we would maintain SSH protocol code |
| 3. OpenSSH binary (`ssh -tt`) | yes | no | medium | rejected: second SSH stack, key written to a file, binary in every package |
| **4. Docker API through `docker system dial-stdio` over SSH** | yes | **no** | medium | **chosen** |
| 5. `docker exec -i` without a TTY / 6. `script` wrapper | no / partly | no | low | rejected: not a real shell |

Option 4 is what the Docker CLI itself does for `ssh://` hosts: it runs `docker system dial-stdio` on the host, which
relays its stdin/stdout to the daemon's **unix socket**. Nothing listens on TCP, no daemon setting changes, no port
opens: the roadmap's reason against Docker.DotNet (an API exposed over TCP without auth) stays fully respected. The
same transport later serves inspect, stats, events and images without parsing script output.

## Design

### Transport (engine, `TimeOps.Docker`, still no NuGet package)

- `IDockerShell` gains `OpenStreamAsync(string command, CancellationToken)` → `IDockerStream` (a duplex byte stream,
  disposing closes the channel). Infra implements it with an SSH.NET exec channel **without a PTY** (`SshCommand`
  input stream + output stream) on the session's existing connection; several channels share one connection.
- The command is a constant, `DockerScripts.DialStdio`:
  `sh -c 'if docker info >/dev/null 2>&1; then exec docker system dial-stdio; elif sudo -n docker info >/dev/null 2>&1; then exec sudo -n docker system dial-stdio; else exit 90; fi'`
  (same daemon access rule as the scripts: `docker`, else `sudo -n docker`; missing docker = 91, no access = 90). No
  value is ever part of it.
- `DockerApiClient` (engine): a minimal HTTP/1.1 client over an `IDockerStream`: one request at a time, JSON bodies,
  `Content-Length` and chunked responses, and the **hijack** of `POST /exec/{id}/start` (`Connection: Upgrade`,
  `Upgrade: tcp`; after `101` or `200` the connection is the raw TTY stream). API version: `GET /_ping` reads
  `Api-Version`; requests use `/v1.41` (Docker 20.10+, 2020); an older daemon is refused with a clear message.
- With `Tty: true` the exec stream is raw bytes (no 8-byte stdout/stderr frame headers): stdin goes in, output comes out
  as is, like the pod shell.

### Exec flow

`IDockerContainerShellService.OpenAsync(workspaceId, dockerHostId, container, size, owner, ct)` (its own service; the terminal
service only gains the generic `AttachAsync` / `HasRoom`):

1. Find the Docker host (workspace-scoped) and check the session limit; validate `container` with `ContainerRef`.
2. Open the host's SSH session (pinned host key, server credential: `DockerHostSessions`).
3. Control channel (`dial-stdio` #1): `GET /containers/{ref}/json`: 404 → `DOCKER_CONTAINER_NOT_FOUND`; not running →
   `TERMINAL_CONTAINER_NOT_RUNNING`. Then `POST /containers/{id}/exec` with `Tty: true`, stdin/stdout/stderr attached,
   `Env: ["TERM=xterm-256color"]` and the **fixed** command (bash, else sh; the same text as `PodShell.Command`,
   duplicated because the two engines may not reference each other).
4. Shell channel (`dial-stdio` #2): `POST /exec/{execId}/start` (hijacked) → the terminal stream; then
   `POST /exec/{execId}/resize?h=&w=` on the control channel with the browser's size.
5. `DockerExecTerminalSession : ITerminalSession`: writes go to the stream, `Resize` posts to the control channel,
   reading ends when the stream closes (container shell exited). Disposing closes both channels and the SSH connection.
6. Audit `docker.exec` (new `AuditActions.DockerExec`, new category `docker`), target `DockerContainer/<hostId>/<container>`, details: the
   container id; recorded once the session is registered and **before** any output (like `pod.exec`). Input and output
   are never logged or stored.

Hub: `OpenDockerContainer(workspaceId, dockerHostId, container, columns, rows)` on `/hubs/terminal`, returning
`TerminalOpenResponse` like `OpenPod`. `Input`, `Resize`, `Close`, events, limits, idle timeout and close reasons
(`exited`, `closed`, `idle`, `signed_out`, `connection_lost`) are shared. Errors (returned, not thrown):
`DOCKER_HOST_NOT_FOUND`, `DOCKER_HOST_UNREACHABLE` (SSH failed or a changed host key, like the other Docker host calls;
no docker, no daemon access, daemon too old), `DOCKER_CONTAINER_NOT_FOUND` (also for a malformed name), `TERMINAL_CONTAINER_NOT_RUNNING`, `TERMINAL_SESSION_LIMIT`,
`TERMINAL_INVALID_SIZE`. A failing exec (no `/bin/sh` in the image) writes the daemon's message as the last line and
closes with `exited`, like the pod shell.

7. **Cleanup on close.** Docker does not stop an exec when its client disconnects (the spike: both an idle shell and
   `sleep 300` kept running after the channel closed). The shell exec therefore carries `TIMEOPS_EXEC=<random id>`
   (inherited by everything started in it), and closing the session (any reason: exited, closed, idle, signed out,
   connection lost) starts a fixed, detached cleanup exec in the same container that sends `HUP` to every process whose
   environment holds that marker. The marker reaches it as an environment variable of that exec, never in its command.
   An Api that dies mid-session cannot clean up; the left processes stay until the container restarts. The cleanup
   needs `sh`, `tr`, `grep` and `kill` in the image (busybox and Debian-based images have them; an image without `sh`
   cannot open a shell in the first place); when it fails, the failure is logged (no values) and the session still
   closes.

Services stay split by level, and the exec transport sits behind its own port so it can be replaced without touching
the rest (e.g. a move to another option above):

- `IContainerShellOpener` (Application, `Features/Terminal`): opens a container shell
  on a Docker host and returns an `ITerminalSession`. Implementation `DockerApiContainerShellOpener` (Infra) uses the
  session, `DockerApiConnection` and the cleanup above.
- `IDockerContainerShellService` / `DockerContainerShellService` (Infra/Services/Docker): host lookup, `ContainerRef`,
  the session limit, the opener, the audit entry; then `ITerminalService.AttachAsync` registers the session (limits,
  events, idle timeout, close). `TerminalService` knows nothing about Docker.
- Existing services do not change behaviour: `IDockerShell.RunAsync`, the scripts, `DockerClient`, the Docker app runs
  and `IDockerContainerService` (logs) stay as they are; `OpenStreamAsync`, `DockerApiClient` and the opener are
  additions.
- Host-level container reads stay in `IDockerContainerService`; the Docker app page passes its containers' names.

### UI

Docker app page, **Exec** tab between Logs and Configuration: a Select of the app's containers (service, name, state)
like the Logs tab, the container's state, a Connect / Disconnect button, then the existing `TerminalView` with a new
target kind (`docker-container`). `?container=` is shared with the Logs tab; a container row gets an **Exec** button.
Difference from the mockup (named in `docs/ui.md`): the mockup is a command runner (one input line, output blocks, a
shell select, "quick inspect" buttons); TimeOps opens a real terminal like the pod shell (vim / top / Ctrl+C work, bash
else sh chosen automatically).

## Security

- SSH: pinned host key, the server's credential; the only remote command is the constant `DialStdio`.
- The container reference is validated (`ContainerRef`) and travels in an API path segment (URL-encoded) and JSON
  bodies, never in a command line or a script.
- No host shell is ever started: there is nothing to fall back to.
- Docker daemon access equals root on the host (`AGENTS.md` security rules); exec adds no access the login user did not
  have. Who may open shells is the same as for server and pod terminals until permissions exist.
- Audited before output; input and output never logged or stored.

## Tests

- Engine: `DockerApiClient` against an in-memory fake daemon stream (ping, inspect 200 / 404, exec create, hijacked start
  echoing input, resize, chunked bodies, an old API version refused).
- Integration: `FakeSshConnector` gets a `dial-stdio` responder backed by the same fake; hub tests for open / input /
  resize / close, every error, the audit entry before output, the session limit.
- `RealDockerTests` (opt-in `TIMEOPS_DOCKER_E2E=1`): exec into the nginx container, send `echo …; exit`, read the echo,
  check the session ends.

## Docs and rules updated with the change

- `.claude/rules/docker.md`: "Boundary" (`IDockerShell` also opens a byte stream for `dial-stdio`), "Remote commands"
  (the command line is `DockerScripts.Runner` or the constant `DockerScripts.DialStdio`; values go in scripts as base64
  variables or in Docker API requests, never in a command line).
- `docs/roadmap.md` 4.1: Docker API through SSH (`dial-stdio`) for exec, later stats / events / inspect / images;
  compose stays on scripts; never over TCP.
- `docs/api/terminal.md` (`OpenDockerContainer`), `docs/api/docker.md`, `docs/ui.md`, the user guide.

## Spike results (2026-12-05)

Throwaway console app (outside the repo) on SSH.NET 2026.0.0, against an sshd container with the Docker CLI and the
machine's Docker socket (Docker 27.5.1, API 1.47), target an `nginx:alpine` container:

| Check | Result |
|---|---|
| Duplex byte stream over an exec channel without a PTY (`SshCommand.ExecuteAsync` + `CreateInputStream` + `OutputStream`) | works; several channels on one connection |
| `dial-stdio` command (docker, else `sudo -n`) | works; no daemon access → exit 90 |
| `GET /_ping` | 200, `Api-Version: 1.47` |
| Inspect running / missing container | 200 / 404 |
| Exec create (`Tty: true`, fixed command) | 201 |
| Start with `Connection: Upgrade` | 101, then the raw TTY stream |
| Resize `POST /exec/{id}/resize?h=40&w=120` | 200; `stty size` in the shell printed `40 120`; `tty` = `/dev/pts/0` |
| Quotes, `$`, `$(…)` typed in the shell | arrive unchanged |
| Ctrl+C on `sleep 100` | interrupted, shell alive |
| `exit 3` | stream ends; `GET /exec/{id}/json` → `ExitCode 3`; the `dial-stdio` channel exits 0 |
| Output throughput | 1.4 MiB in 0.2 s |
| Key echo round trip | 1–3 ms (local) |
| Client closes the channel (idle shell, or `sleep 300` running) | **the exec keeps running** → cleanup required (step 7) |
| Cleanup exec: `HUP` to processes with the marker | the marked shell and its `top` stopped |

## Decided (2026-12-05)

1. Minimum Docker version 20.10 (API 1.41); an older daemon gets `DOCKER_HOST_UNREACHABLE` saying so.
2. One SSH connection per shell (like server terminals).
3. No shell select: bash, else sh, like pods.
