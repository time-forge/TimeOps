# Server terminal: interactive SSH shell in the browser

Date: 2026-11-10. Status: implemented 2026-11-10 (approved in conversation: "ok làm và docs đầy đủ nhé"). API: `docs/api/terminal.md`.
Builder decisions made while implementing: `TERMINAL_INVALID_SIZE` (400) for columns/rows outside 1–1000; hub
methods other than `Open` report errors as `HubException("CODE: message")`; fixed dark terminal colours.

## Intent

A user who manages a server in TimeOps wants to type commands on it without leaving the app for an SSH client.
A **Terminal** button opens a full interactive shell on that server, like `ssh user@host` in a real terminal:
`vim`, `top`, `htop`, Tab completion, Ctrl+C and window resizing all work. It uses the credential and pinned host
key TimeOps already stores for the server, so there is nothing to type to log in.

## Goals

- **Terminal** button on the Servers list (per row) and on the server detail page; both open one page,
  `/servers/$serverId/terminal`, inside the app.
- Full interactive shell over SSH with a PTY (`xterm-256color`), resized with the browser window.
- Logs in as the server's stored user with its stored credential; refuses to connect when the host key differs
  from the pinned one.
- Session ends when the page is closed, the browser disconnects, the remote shell exits, the session is idle too
  long, the user logs out, or the user's auth cookie expires.

## Non-goals (this version)

- **Permissions**: every signed-in user may open a terminal (decided: "cứ cho hết, phân quyền sau"). RBAC later.
- **Recording**: no audit of who opened a session, no recording of input/output (builder's call after the user did
  not ask for it; easy to add later as a `terminal_sessions` table).
- Sessions surviving a page reload or a network drop (reattach); several tabs sharing one session.
- File upload/download (SFTP), copy of files into the terminal, multiplexing (tmux-like split panes).
- Terminal in the CLI host (the CLI user already has a terminal).
- Connecting as another user, or `sudo` handled by TimeOps (the user types `sudo` themselves).

## Anti-goals

- Connecting to a server whose host key does not match the pinned fingerprint (refuse, show why).
- A secret (password, private key, passphrase) reaching the browser, a log or an error message.
- Logging terminal input or output (it may contain passwords typed at prompts).
- A session that keeps running on the server after the user left (orphaned SSH connections).
- One user's session readable or writable from another browser connection.
- A shell staying open after its user logged out or their sign-in expired.

## Constraints

- SSH.NET is used only inside `TimeOps.Provisioning` (`AGENTS.md` dependency rules); Application/Infra stay free of
  ASP.NET; the hub lives in `TimeOps.Api`.
- Security rule "user input reaches remote commands only as environment variables" is about **commands TimeOps
  builds**. The terminal is the explicit exception: keystrokes go to an interactive PTY that the user drives, never
  into a command string TimeOps composes. Document this exception in `AGENTS.md` / `.claude/rules/provisioning.md`.
- Sessions are in-process state. With SQLite the Api is single-instance anyway; with several Postgres replicas the
  hub needs sticky sessions (note in `docs/roadmap.md`, no work now).
- No new package: SSH.NET (backend) and `@xterm/xterm` 6 + `@xterm/addon-fit` (frontend, used by the run log) are
  already dependencies.

## Decisions

From the conversation unless marked "builder's call".

| Topic | Decision |
|---|---|
| Entry points | Button/menu item "Terminal" on each row of the Servers list and on the server detail page |
| Page | Route `/servers/$serverId/terminal` inside the app layout (not a new browser tab) |
| Shell | Full interactive PTY shell, like a real SSH session |
| Who | Every signed-in user; permissions later |
| Backend library | SSH.NET `ShellStream` (already a dependency); no new package |
| Transport | SignalR hub `/hubs/terminal`, same cookie auth as `/hubs/runs` (builder's call; plain WebSocket would also work) |
| Frontend | `@xterm/xterm` + `@xterm/addon-fit` (already installed); no other addon |
| Host key | Every server always has a pinned key (`Server` requires it). When the server presents another key (monitoring marks it `warning`, "host key changed"), opening fails with `SERVER_HOST_KEY_MISMATCH`; the page shows the reason and links to the server's edit dialog, the only place that re-trusts a key today (builder's call). The Terminal button is always enabled |
| Page vs bottom dock | Dedicated page, as the user asked ("mở trang terminal"). Deliberate deviation from the KubeLens bottom dock in `docs/ui.md`: record it there; the dock's Terminal tab stays for pod shells later. Build the xterm view as a reusable component (`components/terminal/`) so the dock can host it (builder's call) |
| Disconnect | Closing the page or losing the SignalR connection closes the SSH session; no reattach (builder's call) |
| Recording | None (builder's call, see Non-goals) |
| Sign-in ends | Close the user's sessions: SignalR's built-in `CloseOnAuthenticationExpiration` on the hub (cookie expiry), plus explicit close of all the user's sessions on `POST /auth/logout`. Later: the same call when a user is deleted or locked (user management does not exist yet) |
| Session registry | `ITerminalSessions` (Application/Abstractions) + `InMemoryTerminalSessions` singleton (Infra/Services/Terminal), registered by hand like `IRunLogBuffer`; keyed by session id, holds connection id and user id; no business rules |

## Design

### TimeOps.Provisioning

- New `Ssh/ITerminalSession : IAsyncDisposable` opened from an `IRemoteShell`:
  - `IRemoteShell.OpenTerminalAsync(TerminalSize size, CancellationToken ct) → ITerminalSession`
    (`TerminalSize(Columns, Rows)`), implemented with `SshClient.CreateShellStream("xterm-256color", cols, rows,
    0, 0, bufferSize)`.
  - `WriteAsync(ReadOnlyMemory<byte> input, ct)`, `Resize(TerminalSize)` (SSH `window-change`; SSH.NET exposes it
    on `ShellStream.ChangeWindowSize` in recent versions, otherwise via the channel — builder checks the pinned
    SSH.NET version), an output reader (`ReadAsync(Memory<byte>, ct)` or a callback), and a `Closed` signal when the
    remote shell exits.
- The session owns its `SshClient` (disposing the session closes the connection). Errors after login map to
  `SshConnectException` like the existing shell (no SSH.NET types leak).
- Unit tests: none needed beyond the fake; the PTY path is exercised by the E2E/manual test.

### Application / Infra

- `Application/Features/Terminal/ITerminalService` with one method per use case:
  - `OpenAsync(workspaceId, serverId, TerminalSize size, TerminalOwner owner, ct) → Result<Guid sessionId>`
    (`TerminalOwner(ConnectionId, UserId)`); output and close are pushed through the port `ITerminalEvents`
    (Application/Abstractions, implemented in the Api with `IHubContext`, like `IRunEvents`): loads the server and credential through
    `IServerRepository`/`ICredentialRepository`, connects with `ServerSsh.ConnectPinnedAsync` (pinned key enforced),
    opens the PTY, registers the session, starts the output pump.
  - `WriteAsync(sessionId, ownerConnectionId, input)`, `ResizeAsync(sessionId, ownerConnectionId, size)`,
    `CloseAsync(sessionId, ownerConnectionId)`, `CloseAllAsync(ownerConnectionId)`, `CloseAllForUserAsync(userId)`
    (logout).
  - Every call checks that the session belongs to the calling connection (anti-goal: cross-connection access).
- `ITerminalSessions` registry (singleton, in-memory, `ConcurrentDictionary`), implementation in
  `Infra/Services/Terminal/`. The service itself is scoped like the others; the registry holds the live sessions.
- `TerminalOptions` (`Terminal:`), validated on start (builder picks defaults):
  `IdleTimeoutMinutes` (close a session with no input for N minutes, e.g. 30), `MaxSessionsPerConnection`
  (e.g. 4), `MaxSessions` (whole process, e.g. 50).
- Errors `TerminalErrors` (codes documented in `docs/api/terminal.md`):
  - `TERMINAL_SESSION_LIMIT` 409,
  - `TERMINAL_SESSION_NOT_FOUND` 404 (missing or owned by another connection),
  - reuse `SERVER_NOT_FOUND` 404, `SERVER_HOST_KEY_MISMATCH` 409, `SERVER_CONNECTION_FAILED` 502.
- Output encoding over the hub: UTF-8 text decoded with a stateful `Decoder` so a multi-byte character split across
  reads is not broken (builder's call; base64 of raw bytes is the alternative).
- No database changes.

### Api

- `Hubs/TerminalHub` at `/hubs/terminal`:
  - client → server: `Open(workspaceId, serverId, cols, rows) → TerminalOpenResponse(SessionId?, ErrorCode?,
    ErrorMessage?)` (failures are returned, not thrown, so the page can branch on the code, e.g. host key mismatch), `Input(sessionId, data)`, `Resize(sessionId, cols, rows)`, `Close(sessionId)`.
  - server → client: `TerminalOutput(sessionId, data)`, `TerminalClosed(sessionId, reason?)`.
  - `OnDisconnectedAsync` → `CloseAllAsync(connectionId)`.
  - Mapped with `o.CloseOnAuthenticationExpiration = true`: SignalR closes the connection when the cookie captured at
    connect time expires (it does not slide; with the 14-day cookie this is rare), which runs `OnDisconnectedAsync`.
  - `POST /auth/logout` calls `ITerminalService.CloseAllForUserAsync(userId)` before signing out; closed sessions
    send `TerminalClosed(sessionId, reason)` so the page shows "signed out".
- Output is sent with `IHubContext<TerminalHub>.Clients.Client(connectionId)` (only the owner).
- No REST endpoint is needed; if the frontend wants a pre-check (e.g. disable the button), it uses the existing
  server response (pinned host key present).

### Frontend

- Route `src/routes/_app/servers/$serverId_.terminal.tsx` (trailing `_`: not rendered inside the detail page): header with the server name, host and a connection state (connecting / connected / closed + reason),
  a "Reconnect" button after close, and the xterm view filling the rest of the page.
- `hooks/use-terminal.ts`: one `createHubConnection("/hubs/terminal")`, `Open` on mount with the fitted size,
  `term.onData → Input`, `ResizeObserver` + fit addon → `Resize` (debounced), `Close` on unmount. Automatic
  reconnect does **not** reattach: on reconnect the page shows "closed" and offers a new session.
- Servers list: "Terminal" item in the row's actions menu (`DropdownMenu` in `routes/_app/servers/index.tsx`).
  Server detail: "Terminal" button in the header actions. Always enabled; a host key mismatch is shown on the
  terminal page.
- Theme: terminal colors follow the app's light/dark theme (builder's call on palette).

### Tests

- Integration: `FakeSshConnector` gains a fake terminal session (echo input as output, scripted exit). Tests
  through the hub (SignalR client in the test host): open → output, input echoed, resize accepted, close, closing
  on disconnect, another connection cannot write to the session, host key mismatch → `SERVER_HOST_KEY_MISMATCH`,
  session limit, logout closes the user's sessions, idle timeout closes a session.
- Manual: real server via the dev stack (`vim`, `top`, resize, Ctrl+C, exit).

### Docs to update in the same change

- `docs/api/terminal.md` (hub methods, events, error codes).
- `AGENTS.md` security rules + `.claude/rules/provisioning.md`: the interactive-terminal exception.
- `docs/roadmap.md`: terminal feature entry; sticky sessions note for multi-replica.
- `docs/ui.md`: the terminal page, the two entry points, and the deviation from the bottom dock (with its reason).

## Left to the builder

Exact option defaults, xterm theme, output encoding detail, debounce timings, button placement details within the
existing layouts, and whether `Resize` uses `ShellStream.ChangeWindowSize` or the channel API.
