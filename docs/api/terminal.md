# Terminal API (SignalR `/hubs/terminal`)

An interactive shell (PTY, `xterm-256color`) in the browser: SSH on a server (`Open`), exec in a pod's container
(`OpenPod`, see "Pod shells"), or exec in a Docker host's container (`OpenDockerContainer`, see "Docker container
shells"). Design:
`docs/superpowers/specs/2026-11-10-server-terminal-design.md`. There is no REST endpoint: everything goes through the
hub, authenticated by the same session cookie as the Api. Opening needs the permission
`terminal.use` (`docs/api/permissions.md`).

TimeOps logs in with the server's stored user and credential and **requires the pinned host key**; the shell runs as
that user (type `sudo` yourself when needed). Terminal input and output are never logged or stored.

## Methods (client → server)

| Method | Parameters | Returns | Errors |
|---|---|---|---|
| `Open` | `workspaceId: Guid, serverId: Guid, columns: int, rows: int` | `TerminalOpenResponse { sessionId, errorCode, errorMessage }` | returned (not thrown): `SERVER_NOT_FOUND`, `SERVER_HOST_KEY_MISMATCH`, `SERVER_CONNECTION_FAILED`, `TERMINAL_SESSION_LIMIT`, `TERMINAL_INVALID_SIZE` |
| `OpenPod` | `workspaceId: Guid, clusterId: Guid, ns: string, pod: string, container: string \| null, columns: int, rows: int` | `TerminalOpenResponse` | returned: `CLUSTER_NOT_FOUND`, `CLUSTER_UNREACHABLE` / `CLUSTER_KUBECONFIG_UNREADABLE`, `CLUSTER_RESOURCE_NOT_FOUND` (pod), `CLUSTER_RESOURCE_NAMESPACE_REQUIRED`, `CLUSTER_RESOURCE_FORBIDDEN` (no `pods/exec` permission), `TERMINAL_POD_NOT_RUNNING`, `TERMINAL_CONTAINER_NOT_RUNNING`, `TERMINAL_CONTAINER_NOT_FOUND`, `TERMINAL_SESSION_LIMIT`, `TERMINAL_INVALID_SIZE` |
| `Input` | `sessionId: Guid, data: string` | – | `HubException` `"TERMINAL_SESSION_NOT_FOUND: …"` |
| `Resize` | `sessionId: Guid, columns: int, rows: int` | – | `HubException` `"TERMINAL_SESSION_NOT_FOUND: …"`, `"TERMINAL_INVALID_SIZE: …"` |
| `Close` | `sessionId: Guid` | – | `HubException` `"TERMINAL_SESSION_NOT_FOUND: …"` |

- `columns` and `rows` are 1–1000.
- A session belongs to the **connection** that opened it. Another connection (even of the same user) gets
  `TERMINAL_SESSION_NOT_FOUND`, exactly like a missing session.
- `Input` carries what xterm.js `onData` produces (keystrokes, pastes, control characters) as UTF-8 text. Send it with
  `send` (fire and forget): calls of one connection are processed in order.
- A message may be at most 1 MiB (`TerminalHub.MaxReceiveMessageBytes`); the frontend splits input into 8192-character
  pieces (never cutting a surrogate pair), so large pastes arrive whole and in order.

## Events (server → client)

| Event | Payload | Meaning |
|---|---|---|
| `TerminalOutput` | `sessionId: Guid, data: string` | Shell output (UTF-8, control sequences included); write it to xterm as-is |
| `TerminalClosed` | `sessionId: Guid, reason: string` | The session ended; see reasons below |

Close reasons: `exited` (the shell exited, `exit`/Ctrl+D), `closed` (`Close` was called), `idle` (no input for
`Terminal:IdleTimeoutMinutes`), `signed_out` (`POST /api/v1/auth/logout` and a password change close all the user's sessions),
`connection_lost` (the SSH connection failed). `disconnected` is never sent: when the browser connection drops, its
sessions are closed and nobody is listening.

## Docker container shells

- `OpenDockerContainer(workspaceId: Guid, dockerHostId: Guid, container: string, columns: int, rows: int)` →
  `TerminalOpenResponse`: a shell in a running container of a Docker host (name or id, letters, digits, `_ . -`; any
  container of the host). Errors (returned): `DOCKER_HOST_NOT_FOUND`, `DOCKER_CONTAINER_NOT_FOUND` (also for a malformed
  name), `TERMINAL_CONTAINER_NOT_RUNNING`, `DOCKER_HOST_UNREACHABLE` (SSH failed or a changed host key, no docker, no
  daemon access, a daemon older than Docker 20.10 / API 1.41), `TERMINAL_SESSION_LIMIT`, `TERMINAL_INVALID_SIZE`.
- Transport: the Docker API through `docker system dial-stdio` on the host's SSH session (pinned host key; the only
  remote command is that constant, the daemon's unix socket, never TCP). Two relays per session: control (inspect,
  exec create, resize) and the hijacked exec stream (TTY: raw bytes, stderr merged). The command is fixed: bash, else sh
  (the pod shell's text). Spec: `docs/superpowers/specs/2026-12-05-docker-container-exec-design.md`.
- Docker keeps an exec running when its client leaves, so the shell carries `TIMEOPS_EXEC=<random marker>` and every
  close (any reason) starts a fixed cleanup exec that sends `HUP` to the processes holding it; a failed cleanup is logged
  (no values) and the session closes anyway.
- Opening is audited (`docker.exec`, category `docker`, target `DockerContainer/<hostId>/<container>`, details: the
  container id) once the session is registered and before any output. Input and output are never recorded.
- Same methods, events, limits, idle timeout and close reasons as the other sessions.

## Pod shells

- `OpenPod` reads the pod first: it must be in phase `Running` and the container must be running
  (`TERMINAL_POD_NOT_RUNNING` / `TERMINAL_CONTAINER_NOT_RUNNING` otherwise). `container: null` = the `kubectl.kubernetes.io/default-container`
  annotation, else the first container; init containers are not offered (`TERMINAL_CONTAINER_NOT_FOUND`).
- The command is fixed: `/bin/sh -c "export TERM=xterm-256color; command -v bash … && exec bash || exec sh"` (exec with
  a TTY; stderr is merged into stdout). Nothing the user sends becomes part of a command.
- When the exec itself fails (e.g. the image has no `/bin/sh`), the API server's message (control characters removed)
  is written as the last output line (red) and the session closes with `exited`. A shell exiting with a non-zero code also closes with
  `exited`.
- Opening is audited (`pod.exec`, target `Pod/<ns>/<name>`, details: the container, actor: the hub connection's user)
  once the session is registered and **before** any output is sent; a refused open (limit, errors) is not recorded.
  Input and output are never recorded.
- Same methods, events, limits, idle timeout and close reasons as SSH sessions; `connection_lost` = the exec
  WebSocket closed under a write.

## Lifetime

- Closing the page, a network drop, or a hub reconnect **ends the session** (no reattach). Open a new one.
- When the sign-in cookie the connection started with expires, SignalR closes the connection
  (`CloseOnAuthenticationExpiration`), which ends its sessions.
- Sessions live in the Api process: with several Api replicas (Postgres) the hub needs sticky sessions.

## Errors

| Code | Status | When |
|---|---|---|
| `SERVER_NOT_FOUND` | 404 | The server is not in this workspace |
| `SERVER_HOST_KEY_MISMATCH` | 409 | The server presented another host key than the pinned one (monitoring shows "host key changed"); re-trust it by editing the server |
| `SERVER_CONNECTION_FAILED` | 502 | Unreachable, timeout or authentication failed (message says which) |
| `TERMINAL_SESSION_LIMIT` | 409 | `Terminal:MaxSessionsPerConnection` or `Terminal:MaxSessions` reached |
| `TERMINAL_INVALID_SIZE` | 400 | `columns`/`rows` outside 1–1000 |
| `TERMINAL_SESSION_NOT_FOUND` | 404 | Missing, already closed, or owned by another connection |
| `TERMINAL_POD_NOT_RUNNING` | 409 | The pod is not `Running` |
| `TERMINAL_CONTAINER_NOT_RUNNING` | 409 | The pod runs, but the chosen container does not (waiting, crashed, terminated) |
| `TERMINAL_CONTAINER_NOT_FOUND` | 404 | The pod has no such (regular) container |

## Configuration (`Terminal` section, validated on start)

| Key | Default | Range |
|---|---|---|
| `IdleTimeoutMinutes` | 30 | 1–1440 |
| `MaxSessionsPerConnection` | 4 | 1–16 |
| `MaxSessions` | 50 | 1–500 (whole process; SSH and pod shells together, one connection each) |
| `IdleCheckSeconds` | 60 | 5–3600 |
