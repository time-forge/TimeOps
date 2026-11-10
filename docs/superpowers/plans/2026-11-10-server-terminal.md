# Server Terminal Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A "Terminal" button on the Servers list and server detail opens `/servers/{id}/terminal`: a full interactive
SSH shell (PTY) in the browser, using the server's stored credential and pinned host key.

**Architecture:** `TimeOps.Provisioning` gains a PTY session on `IRemoteShell` (SSH.NET `ShellStream`). A scoped
`TerminalService` (Infra) authorizes and opens sessions; a singleton `InMemoryTerminalSessions` registry owns the live
sessions and their output pumps; output goes to the owning SignalR connection through the `ITerminalEvents` port.
`TerminalHub` (`/hubs/terminal`) is the only transport. The React page hosts xterm.js.

**Tech Stack:** .NET 10, SSH.NET 2026.0.0, ASP.NET Core SignalR, xunit v3; React, TanStack Router, `@xterm/xterm` 6,
`@xterm/addon-fit`, `@microsoft/signalr`.

**Spec:** `docs/superpowers/specs/2026-11-10-server-terminal-design.md`

## Global Constraints

- **No commits** (AGENTS.md): every "checkpoint" step leaves changes uncommitted for the user to review.
- SSH.NET only in `TimeOps.Provisioning`; Application/Infra never reference ASP.NET; the hub lives in `TimeOps.Api`.
- No new NuGet or npm package.
- No magic strings: hub route, method/event names, close reasons, error codes, config keys are constants.
- Never log terminal input or output; never put a secret in a response, log or error.
- Host key pinning: connect only with `ServerSsh.ConnectPinnedAsync` (pinned fingerprint required).
- Every signed-in user may open a terminal (no role check).
- No database changes, no migration.
- `cd backend && ~/.dotnet/dotnet test --solution TimeOps.slnx` and `cd frontend && pnpm lint && pnpm typecheck && pnpm build`
  stay green.

## Review Focus

1. **Remote shell exits** (`exit`, Ctrl+D): the page shows "closed" and the registry has no leftover entry → test in Task 2.
2. **Browser tab closed / network drop** while a long command runs: SSH connection disposed, no orphan → test in Task 2
   (`StopAsync` on the hub client closes the session).
3. **Multi-byte UTF-8 split across reads** (Vietnamese text, box-drawing chars from `htop`): no `�` → unit test of the
   decoder helper in Task 2.
4. **Fast typing / paste of a large block**: input is not reordered or dropped → test in Task 2 (two quick `Input`
   calls arrive in order).
5. **Second browser connection guesses a session id**: write/resize/close refused → test in Task 2.

---

### Task 1: PTY session in TimeOps.Provisioning

**Files:**
- Modify: `backend/Src/TimeOps.Provisioning/Ssh/SshModel.cs` (add types + `IRemoteShell.OpenTerminalAsync`)
- Create: `backend/Src/TimeOps.Provisioning/Ssh/SshNetTerminalSession.cs`
- Modify: `backend/Src/TimeOps.Provisioning/Ssh/SshNetConnector.cs` (`SshNetShell.OpenTerminalAsync`)
- Modify: `backend/Tests/TimeOps.IntegrationTests/Infrastructure/Fakes/FakeSshConnector.cs` (fake session, so the
  solution builds)

**Interfaces:**
- Produces (in `SshModel.cs`):
  - `public readonly record struct TerminalSize(int Columns, int Rows)` — guard 1–1000 each.
  - `public interface ITerminalSession : IAsyncDisposable { ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct); void Resize(TerminalSize size); ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct); }`
    — `ReadAsync` returns 0 when the remote shell has exited/closed.
  - `IRemoteShell`: `Task<ITerminalSession> OpenTerminalAsync(TerminalSize size, CancellationToken ct);`
    The returned session **owns the connection**: disposing the session disposes the `SshClient`; callers do not
    dispose the `IRemoteShell` separately after opening a terminal (document on the method).
- Fake (`FakeSshConnector`): `ConcurrentQueue<FakeTerminal> Terminals`; `FakeTerminal` writes `"fake-shell$ "` on
  open, echoes each input chunk back, ends (Read → 0) after input `"exit\r"`, records `Sizes` (list of
  `TerminalSize`) and `Disposed` (bool).

- [ ] **Step 1:** Add the types and the interface method; implement `SshNetTerminalSession` over
  `client.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 0, 0, 4096)`. Resize: `ShellStream.ChangeWindowSize`
  (check it exists in SSH.NET 2026.0.0; otherwise send `window-change` through the channel). Map post-login failures to
  `SshConnectException` like `SshNetShell` does. Terminal name `"xterm-256color"` is a constant.
- [ ] **Step 2:** Add the fake terminal to `FakeSshConnector.Shell`.
- [ ] **Step 3:** `cd backend && ~/.dotnet/dotnet build TimeOps.slnx` → 0 errors, 0 warnings.
- [ ] **Step 4:** Checkpoint (no commit).

### Task 2: Terminal service, registry, hub

**Files:**
- Create: `backend/Src/TimeOps.Contracts/Terminal/TerminalContracts.cs`
- Create: `backend/Src/TimeOps.Application/Features/Terminal/ITerminalService.cs`, `TerminalErrors.cs`,
  `TerminalOptions.cs`, `TerminalCloseReasons.cs`
- Create: `backend/Src/TimeOps.Application/Abstractions/ITerminalSessions.cs` (registry + `ITerminalEvents`)
- Create: `backend/Src/TimeOps.Infra/Services/Terminal/TerminalService.cs`, `InMemoryTerminalSessions.cs`,
  `Utf8Chunker.cs`
- Modify: `backend/Src/TimeOps.Infra/Extensions/InfraSetup.cs` (singleton registry)
- Create: `backend/Src/TimeOps.Api/Hubs/TerminalHub.cs` (hub + `SignalRTerminalEvents`)
- Create: `backend/Src/TimeOps.Api/Configs/TerminalConfig.cs`
- Modify: `backend/Src/TimeOps.Api/Program.cs`, `backend/Src/TimeOps.Api/appsettings.json`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/TerminalTest/TerminalHubTests.cs`,
  `backend/Tests/TimeOps.IntegrationTests/FeatureTests/TerminalTest/Utf8ChunkerTests.cs`

**Interfaces:**
- Consumes: Task 1 types; `ServerSsh.ConnectPinnedAsync(Server, Credential, ct)`; `IServerRepository.FindAsync`,
  `ICredentialRepository.FindAsync`; `ServerErrors.NotFound/HostKeyMismatch/ConnectionFailed`.
- Produces:
  - Contracts: `public sealed record TerminalOpenResponse(Guid? SessionId, string? ErrorCode, string? ErrorMessage);`
  - `public readonly record struct TerminalOwner(string ConnectionId, Guid UserId);`
  - `ITerminalService`:
    - `Task<Result<Guid>> OpenAsync(Guid workspaceId, Guid serverId, TerminalSize size, TerminalOwner owner, CancellationToken ct)`
    - `Task<Result> WriteAsync(Guid sessionId, string connectionId, string input, CancellationToken ct)`
    - `Task<Result> ResizeAsync(Guid sessionId, string connectionId, TerminalSize size)`
    - `Task<Result> CloseAsync(Guid sessionId, string connectionId)`
    - `Task CloseAllForConnectionAsync(string connectionId)`
    - `Task CloseAllForUserAsync(Guid userId)` (Task 3 uses it)
    - `Task<int> CloseIdleAsync(DateTime now)` (Task 3 uses it)
  - `ITerminalEvents { Task OutputAsync(string connectionId, Guid sessionId, string data); Task ClosedAsync(string connectionId, Guid sessionId, string reason); }`
  - `ITerminalSessions` (registry, singleton): `bool TryAdd(TerminalEntry entry)` (false when a limit is hit),
    `TerminalEntry? Find(Guid sessionId)`, `IReadOnlyList<TerminalEntry> ForConnection(string)`, `ForUser(Guid)`,
    `IdleSince(DateTime cutoff)`, `bool Remove(Guid sessionId)`. `TerminalEntry` holds `Id`, `Owner`, `ServerId`,
    `ITerminalSession Session`, `LastInputAt`, `CancellationTokenSource` for its pump.
  - `TerminalCloseReasons` constants: `Exited = "exited"`, `Closed = "closed"`, `Disconnected = "disconnected"`,
    `Idle = "idle"`, `SignedOut = "signed_out"`, `Lost = "connection_lost"`.
  - `TerminalErrors.Codes`: `SessionNotFound = "TERMINAL_SESSION_NOT_FOUND"` (404), `SessionLimit = "TERMINAL_SESSION_LIMIT"` (409).
  - `TerminalOptions` (section `Terminal`): `IdleTimeoutMinutes` = 30 (1–1440), `MaxSessionsPerConnection` = 4 (1–16),
    `MaxSessions` = 50 (1–500), `IdleCheckSeconds` = 60 (5–3600); `IsValid()`; bound in `TerminalConfig` with
    `ValidateOnStart`.
  - `TerminalHub` (`Route = "/hubs/terminal"`, `[Authorize]` like `RunsHub`):
    `Task<TerminalOpenResponse> Open(Guid workspaceId, Guid serverId, int columns, int rows)`,
    `Task Input(Guid sessionId, string data)`, `Task Resize(Guid sessionId, int columns, int rows)`,
    `Task Close(Guid sessionId)`; events `Events.Output = "TerminalOutput"` `(sessionId, data)`,
    `Events.Closed = "TerminalClosed"` `(sessionId, reason)`; `OnDisconnectedAsync` → `CloseAllForConnectionAsync`.
    User id from `Context.UserIdentifier` (Guid).
  - `Utf8Chunker` (stateful `Decoder` wrapper): `string Decode(ReadOnlySpan<byte> bytes)` keeps an incomplete
    trailing sequence for the next call.

Behaviour notes the tests pin:
- `OpenAsync`: server missing in workspace → `SERVER_NOT_FOUND`; `SshFailure.HostKeyMismatch` →
  `SERVER_HOST_KEY_MISMATCH`; other `SshConnectException` → `SERVER_CONNECTION_FAILED`; limit → `TERMINAL_SESSION_LIMIT`
  (dispose the just-opened session). On success start the pump: `ReadAsync` loop → `Utf8Chunker` → `OutputAsync`; on 0
  or failure: remove entry, dispose, `ClosedAsync(Exited | Lost)`. The pump uses only singletons (registry, events,
  `TimeProvider`), never the scoped service's dependencies.
- Explicit `CloseAsync` / disconnect / idle / sign-out: remove entry, cancel pump, dispose session, send `ClosedAsync`
  with the matching reason (disconnect sends nothing: the client is gone).
- A session id owned by another connection behaves exactly like a missing one (`TERMINAL_SESSION_NOT_FOUND`).

- [ ] **Step 1: Write the failing tests** in `TerminalHubTests` (copy the `ConnectAsync` helper from `RunsHubTests`;
  host via `NewHost()`, server via `CreateAsync(ws, Create(host))`):
  - `Open_ShowsPromptAndEchoesInput`: open 80×24 → receive output containing `"fake-shell$ "`; `Input("ls\r")` →
    output contains `"ls\r"`.
  - `Input_TwoQuickChunks_ArriveInOrder`: `Input("a")`, `Input("b")` without awaiting output → concatenated output
    contains `"ab"`.
  - `Resize_IsForwarded`: `Resize(120, 40)` → `api.Ssh.Terminals.Last().Sizes` contains `new TerminalSize(120, 40)`.
  - `Exit_ClosesWithReasonExited`: `Input("exit\r")` → `TerminalClosed` with `"exited"`; fake `Disposed == true`.
  - `Close_DisposesSession`: `Close(id)` → `TerminalClosed` with `"closed"`, `Disposed == true`.
  - `Disconnect_DisposesSession`: `hub.StopAsync()` → within 20 s fake `Disposed == true`.
  - `OtherConnection_CannotUseSession`: second hub connection `Input(id, "x")` → `HubException`; first session still
    open (no `Closed` event).
  - `Open_HostKeyChanged_ReturnsMismatch`: `api.Ssh.RotateHostKey(host)` → `ErrorCode == "SERVER_HOST_KEY_MISMATCH"`,
    `SessionId == null`.
  - `Open_ServerOfAnotherWorkspace_ReturnsNotFound` → `"SERVER_NOT_FOUND"`.
  - `Open_MoreThanPerConnectionLimit_ReturnsLimit`: 5th open on one connection → `"TERMINAL_SESSION_LIMIT"`, 5th fake
    disposed.
  - `Utf8ChunkerTests.SplitMultibyte_IsJoined`: bytes of `"tiếng ─"` split at every offset → concatenation equals the
    original string.
- [ ] **Step 2:** Run `~/.dotnet/dotnet test --solution TimeOps.slnx --filter "FullyQualifiedName~TerminalTest"` →
  compile failure (types missing).
- [ ] **Step 3:** Implement the files above. Register `ITerminalSessions` as singleton in `InfraSetup` next to
  `IRunLogBuffer`; `TerminalService` is picked up by the Scrutor convention. `TerminalConfig.AddTimeOpsTerminal(...)`
  registers options and `ITerminalEvents → SignalRTerminalEvents`; `Program.cs` maps the hub (Task 3 adds the
  expiration option).
- [ ] **Step 4:** Run the filtered tests → all pass; then the full suite → green.
- [ ] **Step 5:** Checkpoint (no commit).

### Task 3: Close on sign-out, cookie expiry and idle

**Files:**
- Modify: `backend/Src/TimeOps.Api/Program.cs` (`MapHub<TerminalHub>(TerminalHub.Route, o => o.CloseOnAuthenticationExpiration = true)`)
- Modify: `backend/Src/TimeOps.Api/Endpoints/AuthEndpoints.cs` (logout)
- Create: `backend/Src/TimeOps.Api/Workers/TerminalIdleWorker.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/TerminalTest/TerminalHubTests.cs`

**Interfaces:**
- Consumes: `ITerminalService.CloseAllForUserAsync(Guid)`, `CloseIdleAsync(DateTime)`, `TerminalOptions.IdleCheckSeconds`.

- [ ] **Step 1: Write the failing tests:**
  - `Logout_ClosesUsersSessions`: open a session, `POST /api/v1/auth/logout` with the same cookie → `TerminalClosed`
    with `"signed_out"`, fake disposed.
  - `CloseIdle_ClosesSessionsWithoutRecentInput`: open, resolve `ITerminalService` from a scope of `api.Services`,
    `CloseIdleAsync(DateTime.UtcNow.AddMinutes(31))` → returns 1, `TerminalClosed` with `"idle"`.
  - `CloseIdle_RecentInput_KeepsSession`: `CloseIdleAsync(DateTime.UtcNow.AddMinutes(29))` → returns 0.
- [ ] **Step 2:** Run filtered tests → the three fail.
- [ ] **Step 3:** Logout: when `http.User` is authenticated, call `CloseAllForUserAsync(UserId(user))` before
  `SignOutAsync` (endpoint stays `AllowAnonymous`). Worker: `BackgroundService` + `PeriodicTimer(IdleCheckSeconds)` →
  `CloseIdleAsync(time.GetUtcNow().UtcDateTime)` in a new scope; log only the count. Map the hub with the expiration
  option.
- [ ] **Step 4:** Filtered tests pass; full suite green.
- [ ] **Step 5:** Checkpoint (no commit).

### Task 4: Frontend terminal page and entry points

**Files:**
- Create: `frontend/src/components/terminal/terminal-view.tsx` (reusable xterm view; the dock can host it later)
- Create: `frontend/src/hooks/use-terminal.ts`
- Create: `frontend/src/routes/_app/servers/$serverId_.terminal.tsx`
- Modify: `frontend/src/routes/_app/servers/index.tsx` (row menu item "Terminal", `SquareTerminal` icon, before "Edit")
- Modify: `frontend/src/routes/_app/servers/$serverId.tsx` (header button "Terminal", variant `outline`, before "Edit")
- Generated: `frontend/src/routeTree.gen.ts` (by the router plugin during `pnpm build`/`dev`)

**Interfaces:**
- Consumes: hub contract from Task 2 (`/hubs/terminal`, `Open/Input/Resize/Close`, `TerminalOutput`, `TerminalClosed`,
  `TerminalOpenResponse`); `createHubConnection` from `lib/signalr.ts`; server query (`useGetServerById` or the
  existing hook used by `$serverId.tsx`) for name/host.
- Produces:
  - `useTerminal(workspaceId: string | undefined, serverId: string, term: Terminal | null) → { state: "connecting" | "connected" | "closed"; reason?: string; errorCode?: string; reconnect(): void }`
  - `<TerminalView onReady={(term: Terminal, fit: FitAddon) => void} />` — creates the xterm instance (font like
    `RunLog`, `cursorBlink: true`, interactive), fits on `ResizeObserver`, disposes on unmount. Does **not** sanitize
    output (it is the user's own interactive shell).

- [ ] **Step 1:** `TerminalView` + `useTerminal`: open with `fit.proposeDimensions()`; `term.onData → Input`;
  resize → `Resize` debounced 150 ms; `TerminalOutput` for the current session → `term.write`; `TerminalClosed` →
  state `closed` + reason; `onreconnected` → state `closed` (no reattach); unmount → `Close` then `stop()`.
- [ ] **Step 2:** Page: header (back link to the server, name, `user@host:port`, state badge), full-height terminal,
  closed overlay with the reason text and a "Reconnect" button; for `SERVER_HOST_KEY_MISMATCH` the overlay links to the
  server detail page (edit dialog re-trusts the key). Reason texts: exited "The shell exited.", closed "Session
  closed.", idle "Closed after 30 minutes without input.", signed_out "You signed out.", connection_lost "The
  connection to the server was lost.", disconnected/reconnect "Connection to TimeOps was interrupted."
- [ ] **Step 3:** Entry points in list menu and detail header navigate to `/servers/$serverId/terminal`.
- [ ] **Step 4:** `cd frontend && pnpm lint && pnpm typecheck && pnpm build` → all pass.
- [ ] **Step 5:** Manual check with `pnpm dev` + Api against a real server: `ls`, `vim`, `top`, resize the window,
  Ctrl+C, `exit`, close tab (Api log shows no error). Report what was and was not checked.
- [ ] **Step 6:** Checkpoint (no commit).

### Task 5: Documentation

**Files:**
- Create: `docs/api/terminal.md` (hub route, auth, methods with parameters, events, `TerminalOpenResponse`, error codes
  `SERVER_NOT_FOUND`, `SERVER_HOST_KEY_MISMATCH`, `SERVER_CONNECTION_FAILED`, `TERMINAL_SESSION_LIMIT`,
  `TERMINAL_SESSION_NOT_FOUND`, close reasons, `Terminal:*` options with defaults)
- Modify: `AGENTS.md` (Security rules: the interactive-terminal exception to "user input only as environment variables";
  never log terminal I/O) — stay under 200 lines
- Modify: `.claude/rules/provisioning.md` (`ITerminalSession`, ownership of the connection, same exception)
- Modify: `.claude/rules/backend.md` (repository-exception list unchanged; add `ITerminalSessions` next to the
  singleton registration note if one exists)
- Modify: `docs/roadmap.md` (terminal feature done; sticky sessions needed for several Api replicas)
- Modify: `docs/ui.md` (terminal page, two entry points, deliberate deviation from the bottom dock and why)
- Modify: `docs/superpowers/specs/2026-11-10-server-terminal-design.md` (status: implemented; any builder decision
  that changed)

- [ ] **Step 1:** Write/update the files above.
- [ ] **Step 2:** Run the `convention-reviewer` agent on the whole change; fix what it finds.
- [ ] **Step 3:** Full backend tests + frontend lint/typecheck/build green; checkpoint (no commit).
