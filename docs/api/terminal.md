# Terminal API (SignalR `/hubs/terminal`)

An interactive SSH shell (PTY, `xterm-256color`) on a server, in the browser. Design:
`docs/superpowers/specs/2026-11-10-server-terminal-design.md`. There is no REST endpoint: everything goes through the
hub, authenticated by the same session cookie as the Api. Every signed-in user may open a terminal (permissions come
later).

TimeOps logs in with the server's stored user and credential and **requires the pinned host key**; the shell runs as
that user (type `sudo` yourself when needed). Terminal input and output are never logged or stored.

## Methods (client → server)

| Method | Parameters | Returns | Errors |
|---|---|---|---|
| `Open` | `workspaceId: Guid, serverId: Guid, columns: int, rows: int` | `TerminalOpenResponse { sessionId, errorCode, errorMessage }` | returned (not thrown): `SERVER_NOT_FOUND`, `SERVER_HOST_KEY_MISMATCH`, `SERVER_CONNECTION_FAILED`, `TERMINAL_SESSION_LIMIT`, `TERMINAL_INVALID_SIZE` |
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
`Terminal:IdleTimeoutMinutes`), `signed_out` (`POST /api/v1/auth/logout` closes all the user's sessions),
`connection_lost` (the SSH connection failed). `disconnected` is never sent: when the browser connection drops, its
sessions are closed and nobody is listening.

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

## Configuration (`Terminal` section, validated on start)

| Key | Default | Range |
|---|---|---|
| `IdleTimeoutMinutes` | 30 | 1–1440 |
| `MaxSessionsPerConnection` | 4 | 1–16 |
| `MaxSessions` | 50 | 1–500 (whole process; one SSH connection each) |
| `IdleCheckSeconds` | 60 | 5–3600 |
