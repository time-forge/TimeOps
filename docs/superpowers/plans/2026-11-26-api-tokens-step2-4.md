# API tokens, steps 2–4 (API, MCP authentication, UI) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A signed-in user creates a personal access token in Settings, pastes it into Claude (Code or claude.ai
connector), and MCP calls run as that user, limited to the token's workspaces and scopes. The static `Mcp:ApiKey` goes.

**Architecture:** `IApiTokenService` (Application) / `ApiTokenService` (Infra) behind cookie-only endpoints
`/api/v1/auth/tokens` and `/api/v1/admin/tokens`. `/mcp` authenticates through a new port `IApiTokenAuthenticator`,
called by an `ApiTokenAuthenticationHandler` in `TimeOps.Mcp` (which now references Application + Contracts), with an
in-memory failed-attempt limiter. The React Settings page gets an "Access tokens" card.

**Tech Stack:** .NET 10, EF Core, FluentValidation, FluentResults, ModelContextProtocol.AspNetCore 2.4.0; React,
TanStack Query, react-hook-form + zod, shadcn (Base UI).

**Spec:** `docs/superpowers/specs/2026-11-26-api-tokens-design.md`. Step 1 (data) is done:
`ApiToken`, `ApiTokenScopes`, `IApiTokenRepository` (`FindByHashAsync`, `FindAsync`, `FindForUserAsync`,
`ListForUserAsync`, `ListAllAsync`, `ListUnrevokedForUserAsync`, `CountActiveForUserAsync`, `NameExistsAsync`).

## Global Constraints

- **Agents never commit**: every "commit" point means "leave the change in the working tree".
- `Application` / `Infra` never reference ASP.NET; `TimeOps.Mcp` references only Application and Contracts (+ ASP.NET, MCP SDK).
- Services return `Result`/`Result<T>`; errors only from the `ApiTokenErrors` catalog; command methods validate first.
- No magic strings; UTC `DateTime` from `TimeProvider`; never log a token, its hash or `Mcp` secrets.
- Values from the spec: token = `tops_` + Base64url(32 random bytes) = **48** chars; stored as SHA-256 lowercase hex;
  display prefix = first **12** chars; scopes offered `mcp:read`, `mcp:logs`; expiry choices **7, 30, 90 (default), 180,
  365** days; **50** active tokens per user; failed authentications per client IP **20 per minute** default
  (`Mcp:FailedAuthPerMinute`, 1–1000) then **429**; tokens work on **`/mcp` only**; token endpoints are cookie-only.
- Error codes: `API_TOKEN_NOT_FOUND` (404), `API_TOKEN_NAME_TAKEN` (409), `API_TOKEN_LIMIT_REACHED` (409),
  `API_TOKEN_WORKSPACE_NOT_FOUND` (400), validation (400).
- Audit (`AuditCategory.Auth`): `token.create`, `token.revoke`, `token.revoke_all`; details name id, name, prefix,
  scopes, workspace ids; never the token or hash.
- Backend tests on SQLite and Postgres; frontend: `pnpm lint && pnpm typecheck && pnpm build` (no frontend test runner).

## Review Focus

1. **Token sent with surrounding whitespace or lowercase `bearer`** (copy-paste into a connector form): accepted when
   the token itself is right → Task 3 test `Mcp_TokenWithSpacesAndLowercaseScheme_Authenticates`.
2. **A token of a user who was later locked out or deleted** keeps working only until the next request: refused →
   Task 3 tests (locked out → 401; deleted → token gone → 401).
3. **Creating a token right after revoking one with the same name** works (name check is active-only) → Task 1 test.
4. **Rate limit must not punish good clients**: a valid token from the same IP still works below the limit, and only
   failures count → Task 3 test.
5. **The token value never comes back after creation** (list, admin list, audit details) → Task 1 tests assert no
   `tops_` value beyond the 12-char prefix in list JSON and in the audit row.

---

### Task 1: Token API (service, endpoints, docs)

**Files:**
- Create: `backend/Src/TimeOps.Contracts/ApiTokens/ApiTokenContracts.cs`
- Create: `backend/Src/TimeOps.Application/Features/ApiTokens/` — `IApiTokenService.cs`, `ApiTokenErrors.cs`,
  `ApiTokenAudit.cs`, `ApiTokenMappings.cs`, `ApiTokenValues.cs` (generate + hash), `Validators/CreateApiTokenRequestValidator.cs`
- Create: `backend/Src/TimeOps.Infra/Services/ApiTokens/ApiTokenService.cs`
- Create: `backend/Src/TimeOps.Api/Endpoints/ApiTokenEndpoints.cs`
- Modify: `backend/Src/TimeOps.Domains/Entities/AuditEvent.cs` (`AuditActions.ApiTokenCreate = "token.create"`, `ApiTokenRevoke = "token.revoke"`, `ApiTokenRevokeAll = "token.revoke_all"`)
- Modify: `docs/api/auth.md` (endpoints + codes), `docs/database.md` audit action list
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/ApiTokenTest/ApiTokenApiTests.cs`

**Interfaces:**
- Produces (Contracts, namespace `TimeOps.Contracts.ApiTokens`):
  - `enum ApiTokenStatus { Active, Expired, Revoked }`
  - `record CreateApiTokenRequest(string Name, IReadOnlyList<string> Scopes, bool AllWorkspaces, IReadOnlyList<Guid> WorkspaceIds, int ExpiresInDays)`
  - `record ApiTokenWorkspaceResponse(Guid Id, string Name)`
  - `record ApiTokenResponse(Guid Id, string Name, string DisplayPrefix, IReadOnlyList<string> Scopes, bool AllWorkspaces, IReadOnlyList<ApiTokenWorkspaceResponse> Workspaces, ApiTokenStatus Status, DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastUsedAt, DateTime? RevokedAt, string? OwnerEmail)` (`OwnerEmail` only in the admin list)
  - `record CreatedApiTokenResponse(ApiTokenResponse Token, string Value)`
- Produces (Application): `ApiTokenValues.Generate() → string` (48 chars, `tops_` + `Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))`), `ApiTokenValues.Hash(string token) → string` (SHA-256 lowercase hex), `ApiTokenValues.IsWellFormed(string token) → bool`.
- Produces `IApiTokenService`:
  - `Task<Result<IReadOnlyList<ApiTokenResponse>>> ListMineAsync(Guid userId, CancellationToken ct)`
  - `Task<Result<CreatedApiTokenResponse>> CreateAsync(Guid userId, CreateApiTokenRequest request, CancellationToken ct)`
  - `Task<Result> RevokeMineAsync(Guid userId, Guid tokenId, CancellationToken ct)`
  - `Task<Result<IReadOnlyList<ApiTokenResponse>>> ListAllAsync(CancellationToken ct)`
  - `Task<Result> RevokeAsync(Guid tokenId, CancellationToken ct)`
- Routes: `GET/POST /api/v1/auth/tokens`, `DELETE /api/v1/auth/tokens/{tokenId:guid}` (any signed-in user);
  `GET /api/v1/admin/tokens`, `DELETE /api/v1/admin/tokens/{tokenId:guid}` (`Policies.SystemAdmin`). Operation names
  `ListMyApiTokens`, `CreateApiToken`, `RevokeMyApiToken`, `ListAllApiTokens`, `RevokeApiToken`. User id from
  `ClaimTypes.NameIdentifier` as `AuthEndpoints` does.

- [ ] **Step 1: Write failing tests** (`ApiTokenApiTests`, `IClassFixture<TimeOpsApiFactory>`, signed-in admin client):
  - `Create_Valid_ReturnsValueOnce`: 201/200 with `Value` 48 chars starting `tops_`, `Token.DisplayPrefix == Value[..12]`, status `Active`, expiry = now + days; `GET` list contains it and the list JSON does not contain `Value`.
  - `Create_DefaultScopesAndWorkspaces_RoundTrip`: two workspaces selected → response lists both with names.
  - `Create_Invalid_ReturnsValidation` (theory): empty name, 101-char name, no scopes, scope `mcp:write`, expiry 45, no workspace and not all, all with ids → 400 `VALIDATION_FAILED` (the `CommonErrors` validation code).
  - `Create_UnknownWorkspace_ReturnsWorkspaceNotFound` → 400 `API_TOKEN_WORKSPACE_NOT_FOUND`.
  - `Create_TakenName_ReturnsConflict` (also `" Claude Code "` vs `"Claude Code"`) → 409 `API_TOKEN_NAME_TAKEN`; after revoking the first, the same name → success.
  - `Create_OverLimit_ReturnsConflict`: 50 tokens then the 51st → 409 `API_TOKEN_LIMIT_REACHED` (own factory: global state).
  - `Revoke_Own_SetsRevoked`; `Revoke_Twice_IsIdempotent` (204 both); `Revoke_Unknown_ReturnsNotFound` → 404 `API_TOKEN_NOT_FOUND`.
  - `AdminList_ShowsOwnerEmail`; `AdminRevoke_OtherUsersToken_Works`; a non-admin user (created with role `user` through `UserManager`, signed in via `/auth/login`) → `GET /admin/tokens` 403, and revoking the admin's token through `/auth/tokens/{id}` → 404.
  - `Create_And_Revoke_AreAudited`: `audit_events` rows `token.create`, `token.revoke` with the user as actor, details without `Value` or hash.
- [ ] **Step 2: Run, see them fail** — `cd backend && ~/.dotnet/dotnet test --project Tests/TimeOps.IntegrationTests -- --filter-class "*ApiTokenApiTests"` → build errors.
- [ ] **Step 3: Implement** contracts, `ApiTokenValues`, validator (scopes ⊆ `ApiTokenScopes.Offered`, non-empty, distinct; `ExpiryDayChoices`; name 1–100 after trim; workspace rule), errors, audit factory (`ApiTokenAudit.Created/Revoked/RevokedAll`), mappings (status from `IsActive`/`RevokedAt`; workspace names from `IWorkspaceRepository.ListAsync`), `ApiTokenService` (order in create: validate → limit (`CountActiveForUserAsync`) → name → workspaces exist → generate → save → audit), endpoints. `RevokeMineAsync` / `RevokeAsync` are idempotent (revoking a revoked token is success, no second audit).
- [ ] **Step 4: Run, see them pass** (Step 2 command), then on Postgres (`TIMEOPS_TEST_DB_PROVIDER=postgres`).
- [ ] **Step 5: Docs** — `docs/api/auth.md`: the five endpoints, request/response shapes, codes. Leave uncommitted.

---

### Task 2: Password reset revokes the user's tokens

**Files:**
- Modify: `backend/Src/TimeOps.Infra/Services/Auth/AccountRecoveryService.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/ApiTokenTest/ApiTokenResetTests.cs`

**Interfaces:** Consumes `IApiTokenRepository.ListUnrevokedForUserAsync`, `ApiTokenAudit.RevokedAll(user, count)`.

- [ ] **Step 1: Failing test** `ResetPassword_RevokesAllTokensOfThatUserOnly`: admin creates two tokens via the API, another user has one; `IAccountRecoveryService.ResetPasswordAsync` for the admin → admin's tokens `Revoked`, the other user's `Active`, one `token.revoke_all` audit row (count 2). Also `ResetPassword_NoTokens_NoRevokeAllAudit`.
- [ ] **Step 2: Run, see it fail** (`--filter-class "*ApiTokenResetTests"`).
- [ ] **Step 3: Implement**: load unrevoked tokens and `Revoke(now)` each **before** `users.UpdateAsync` (same `DbContext`: Identity's save persists both), audit only when count > 0.
- [ ] **Step 4: Pass** on SQLite and Postgres. Leave uncommitted.

---

### Task 3: `/mcp` authenticates with tokens (static key removed)

**Files:**
- Create: `backend/Src/TimeOps.Application/Features/ApiTokens/IApiTokenAuthenticator.cs` (+ `TokenIdentity` record)
- Create: `backend/Src/TimeOps.Infra/Services/ApiTokens/ApiTokenAuthenticator.cs`
- Create: `backend/Src/TimeOps.Mcp/Authentication/ApiTokenAuthenticationHandler.cs`, `FailedAuthLimiter.cs`, `McpClaims.cs`
- Create: `backend/Src/TimeOps.Mcp/McpCaller.cs`, `backend/Src/TimeOps.Mcp/Tools/WorkspaceTools.cs`
- Delete: `backend/Src/TimeOps.Mcp/Authentication/McpApiKeyHandler.cs`
- Modify: `TimeOps.Mcp.csproj` (references Application, Contracts), `McpOptions.cs` (remove `ApiKey`, add `FailedAuthPerMinute`), `McpSetup.cs`
- Modify: `backend/Src/TimeOps.Api/appsettings.json` (remove `Mcp:ApiKey`; leaked key gone from config), `appsettings.Development.local.json.example`, `docs/mcp.md`, `AGENTS.md` (Mcp line: "references Application, Contracts")
- Test: rewrite `backend/Tests/TimeOps.IntegrationTests/FeatureTests/McpTest/McpTests.cs`

**Interfaces:**
- `record TokenIdentity(Guid UserId, string Email, IReadOnlyList<string> Roles, Guid TokenId, IReadOnlyList<string> Scopes, bool AllWorkspaces, IReadOnlyList<Guid> WorkspaceIds)`
- `IApiTokenAuthenticator.AuthenticateAsync(string token, CancellationToken ct) → Task<TokenIdentity?>`: null when malformed (`ApiTokenValues.IsWellFormed`), unknown, inactive, user missing or locked out (`UserManager.IsLockedOutAsync`). Records use (`RecordUse` + save when it returns true).
- `McpClaims`: `TokenId = "timeops:token_id"`, `Scope = "timeops:scope"`, `Workspace = "timeops:workspace"`, `AllWorkspaces = "timeops:all_workspaces"`. Principal also has `NameIdentifier`, `Name` (email), `Role` per role → `HttpCurrentActor` audits the user.
- `FailedAuthLimiter` (singleton, `TimeProvider`): `bool IsBlocked(string clientKey)`, `void RecordFailure(string clientKey)`; fixed one-minute window per key; key = `Connection.RemoteIpAddress` (forwarded headers are the host's job; documented).
- Handler: no `Bearer` header → `NoResult`; blocked → `Fail` + 429 with `Retry-After` in the challenge; bad token → record failure + `Fail` → 401 `WWW-Authenticate: Bearer`. Scheme name `ApiToken` (constant), policy `Mcp` uses it.
- `McpCaller` (scoped): `bool HasScope(string)`, `bool CanAccess(Guid workspaceId)`, `IReadOnlyList<Guid>? WorkspaceIds` (null = all), from the principal.
- Tool `list_workspaces` (scope `mcp:read`): `[{ id, slug, name }]` of workspaces the token may access (`IWorkspaceService.ListAsync` filtered). Missing scope → `McpException("Missing scope mcp:read")`.
- `McpOptions`: `Enabled` (default false), `FailedAuthPerMinute` (default 20, valid 1–1000).

- [ ] **Step 1: Rewrite `McpTests` (failing)**. `McpApiFactory` sets `Mcp:Enabled=true`; the disabled factory sets `Mcp:Enabled=false` explicitly (the committed `appsettings.json` may enable it). Helper creates a token through `/api/v1/auth/tokens` with the signed-in client. Tests:
  - `ListTools_WithToken_ReturnsTools` (`server_info`, `ping`, `list_workspaces`).
  - `ListWorkspaces_SelectedToken_ReturnsOnlySelected`; `ListWorkspaces_AllToken_ReturnsEvery`.
  - `Mcp_TokenWithSpacesAndLowercaseScheme_Authenticates` (`"bearer  tops_…  "`).
  - `Post_WithoutToken_ReturnsUnauthorized`, `Post_WithUnknownToken_…`, `Post_WithRevokedToken_…`, `Post_WithExpiredToken_…` (fake `TimeProvider` advanced past expiry), `Post_WithSessionCookieOnly_…` → 401.
  - `Post_LockedOutUser_ReturnsUnauthorized` (`UserManager.SetLockoutEndDateAsync`).
  - `Call_SetsLastUsedAt` (list shows `LastUsedAt` after one call).
  - `FailedAttempts_OverLimit_Returns429_ValidTokenFromOtherKeyStillWorks`: with `Mcp:FailedAuthPerMinute=3`, 3 bad → 401, 4th → 429; advancing the fake clock 1 minute → 401 again. (Test host's remote IP is fixed; a valid token below the limit is asserted in a fresh window.)
  - `Post_WhenDisabled_ReturnsNotFound`; `Start_InvalidFailedAuthPerMinute_Fails` (0).
- [ ] **Step 2: Run, see them fail** (`--filter-class "*McpTests"`).
- [ ] **Step 3: Implement** authenticator, limiter, handler, caller, tool; remove the key handler and `ApiKey`; register in `AddTimeOpsMcp`.
- [ ] **Step 4: Pass** on SQLite and Postgres; then full suite on SQLite.
- [ ] **Step 5: Config + docs**: remove `ApiKey` from `appsettings.json` and the example (example keeps `Mcp: { Enabled: false }` with a comment pointing to Settings → Access tokens); `docs/mcp.md` auth section, client snippets with `tops_` tokens, claude.ai connector = "No sign-in" + request header `Authorization: Bearer <token>`, rate limit and proxy note; `AGENTS.md` Mcp line. Leave uncommitted.

---

### Task 4: UI — Settings → Access tokens

**Files:**
- Regenerate: `frontend/src/@types/api.gen.ts` (`pnpm gen:api`, Api running on :5000)
- Create: `frontend/src/@types/models/api-token.ts` (+ export in `models/index.ts`), `frontend/src/services/api/api-token-service.ts`, `frontend/src/hooks/api/use-api-token.ts`
- Create: `frontend/src/components/api-tokens/` — `api-tokens-card.tsx` (list + revoke), `create-api-token-dialog.tsx` (form), `created-api-token-dialog.tsx` (value once + snippets)
- Modify: `frontend/src/routes/_app/settings.tsx` (add the card above "Data source")
- Create: `docs/user-guide/access-tokens.md` (+ link in `docs/user-guide/README.md`); modify `docs/ui.md` (Settings row)

**Interfaces:** service `apiTokenService.{ listMine, create, revokeMine, listAll, revokeAny }` → routes of Task 1; hooks `useGetMyApiTokens`, `useCreateApiToken`, `useRevokeMyApiToken`, `useGetAllApiTokens` (enabled only for `system admin`), `useRevokeApiToken`; query keys `API_TOKEN_QUERY_KEYS`.

- [ ] **Step 1: Card**: table columns name, `displayPrefix…`, scopes (badges), workspaces ("All" or names), expires (relative), last used ("Never"), status `ToneBadge` (active success / expired warning / revoked muted); revoke `IconButton` → `ConfirmDialog` (not type-to-confirm). For system admins, `Tabs` "My tokens" / "All users" (adds Owner column). Empty state explains MCP use.
- [ ] **Step 2: Create dialog** (react-hook-form + zod, `Field`/`FieldError`, Api `details` mapped to fields): name; workspaces radio "Selected workspaces" (checkbox list from `workspaceService.getList`, at least one) / "All workspaces"; scopes checkboxes (`mcp:read` on, `mcp:logs` off + warning text "Log output is sent to your AI provider"); expiry `Select` 7/30/90/180/365, default 90.
- [ ] **Step 3: Created dialog**: the value in a read-only `InputGroup` with copy (`useCopy`), "You will not see this token again", and copyable snippets: `claude mcp add --transport http timeops <origin>/mcp --header "Authorization: Bearer <token>"` and claude.ai connector steps (No sign-in, header `Authorization`, value `Bearer <token>`). `<origin>` = `window.location.origin`.
- [ ] **Step 4: Verify** — `cd frontend && pnpm lint && pnpm typecheck && pnpm build` → no errors.
- [ ] **Step 5: Run it end to end**: Api + Vite running, create a token in Settings, `curl` `tools/call list_workspaces` with it → the selected workspace; revoke in the UI → the same curl → 401.
- [ ] **Step 6: Docs** (user guide page, `docs/ui.md`). Run `convention-reviewer`; leave uncommitted.
