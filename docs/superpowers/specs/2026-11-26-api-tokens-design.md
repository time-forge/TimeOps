# Personal access tokens (design, 2026-11-26)

**Status:** built 2026-11-26 (data, API, `/mcp` authentication, Settings → Access tokens). The static key of the MCP
sample (`Mcp:ApiKey`, `McpApiKeyHandler`) is removed; "Current state" below describes the code before this design.

MCP clients (Claude Code, VS Code / Copilot, kagent) cannot sign in with the session cookie. Step 1 of the MCP server
accepts one static key from configuration: it names no user, so tools cannot act with a user's rights and the audit
log has no actor. This design adds **personal access tokens** (PATs): a user creates a token in the UI, gives it to an
MCP client, and every call through it runs **as that user**, limited to the workspaces and scopes chosen for the token.
Model: GitHub fine-grained tokens ("All repositories" / "Only select repositories"), Gitea and Grafana tokens.

## Current state

| Piece | Today |
|---|---|
| Ownership | Clusters, applications, servers, credentials... belong to a **workspace** (`workspace_id`), not to a user. `CreatedBy` / `UpdatedBy` are audit strings, not ownership |
| Users and roles | ASP.NET Core Identity, installation-level. Fixed global roles (`dev`, `admin`, `system admin`, `user`); only the `SystemAdmin` policy is enforced. **No workspace membership yet**: every signed-in user sees every workspace (`workspace_members` planned) |
| Auth | Same-origin cookie (`timeops.auth`), fallback policy "authenticated user" on every endpoint |
| MCP | `TimeOps.Mcp`, `POST /mcp`, scheme `McpApiKey` (static key), sample tools only |
| Password reset | Host command `TimeOps.Api reset-password` → `IAccountRecoveryService.ResetPasswordAsync`. No change-password endpoint yet |

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Owner | A token belongs to **one user** (`user_id`). It never has more rights than its user | One identity model: a token is "this user, narrowed" |
| Workspaces | Chosen at creation: **selected workspaces** (default; at least one) **or all workspaces**. Effective access = token's workspaces ∩ workspaces the user can access. Today "user can access" = all workspaces; with `workspace_members` it becomes the user's memberships, and "all" follows new memberships automatically | Several projects in one token (cross-workspace questions) without handing out everything by default |
| Scopes | Fixed list, constants in `ApiTokenScopes`: `mcp:read` (status, lists, events), `mcp:logs` (pod logs, run logs: application output may hold personal or secret data and goes to an LLM provider). `mcp:write` reserved for write tools, not offered yet. At least one scope | Logs are the riskiest read; they get their own switch |
| Where tokens work | **`/mcp` only** in this step. `/api` keeps the cookie alone (its CSRF model is untouched). The CLI decides later whether tokens open `/api` | Smallest surface first |
| Format | `tops_` + Base64url of 32 random bytes (`RandomNumberGenerator`), 48 characters. Shown **once**, at creation | The prefix makes leaked tokens recognisable (secret scanners, logs review) |
| Storage | **SHA-256** of the token (hex, unique index), never the token. Not `ISecretProtector`: a token is never decrypted, and 256 random bits need no slow hash | Same as GitHub / Gitea; a database copy yields no usable token |
| Display | `display_prefix`: the first 12 characters (`tops_AbCdEfG`), so a user tells tokens apart | Identifies without revealing |
| Expiry | **Required.** Choices 7, 30, **90 (default)**, 180, 365 days. No "never" | A forgotten token dies on its own |
| Revocation | User revokes own tokens; a system admin revokes anyone's. **Resetting a password revokes all of that user's tokens** (same transaction); the future change-password and delete-user flows do the same (delete-user: cascade) | A reset means "the account may be compromised" |
| Limits | At most **50 active tokens per user** | Bounds the table and the UI list |
| Last use | `last_used_at` written at most once per minute per token | Shows stale tokens without a write per request |
| Audit | `token.create`, `token.revoke`, `token.revoke_all` (reset), category `Auth`. Details: token id, name, prefix, scopes, workspace ids; **never the token or its hash**. Calls made with a token are audited as today, with the user as actor | Who created what, and who did what through it |
| Workspaces deleted | `api_token_workspaces` rows cascade. A "selected" token left with no workspace still authenticates but sees nothing (`list_workspaces` is empty) | No surprise widening |
| Static key | `Mcp:ApiKey` and `McpApiKeyHandler` are **removed** when this ships. `Mcp:Enabled` stays | One mechanism |
| Internet exposure | **The operator's choice.** TimeOps never refuses a public `/mcp`; it documents the trade-off and is safe when exposed (rate limit below, tokens only, no cookie on `/mcp`) | claude.ai connectors need a public URL; whoever runs TimeOps decides |
| Failed attempts | **Rate limited** on `/mcp`: failed token authentications per client IP (fixed window, e.g. 20 per minute, `Mcp:FailedAuthPerMinute`), then 429 until the window ends. Successful calls are not limited in this step. Behind an ingress or tunnel the client IP comes from `X-Forwarded-For` only when the proxy is trusted (`ForwardedHeaders` with configured known proxies/networks); otherwise every caller shares the proxy's IP and one bad client locks out all, which the docs state | A public endpoint must not be a free guessing oracle, even with 256-bit tokens; also cuts log noise |

## Data model (both providers, migrations in `Migrations.Sqlite` and `Migrations.Postgres`)

`ApiToken` (Domains, `AggregateRoot`, installation-level like `User`):

| Column | Type | Notes |
|---|---|---|
| `id` | uuid | `Guid.CreateVersion7()` |
| `user_id` | uuid FK → `users`, `ON DELETE CASCADE` | indexed |
| `name` | varchar(100) | trimmed; unique per user among **active** tokens (not revoked, not expired), exact match, checked by the service |
| `token_hash` | char(64) | unique index (lookup on every call) |
| `display_prefix` | varchar(12) | first 12 characters of the token |
| `scopes` | varchar(200) | space-separated constants of `ApiTokenScopes` |
| `all_workspaces` | bool | |
| `expires_at` | timestamp (UTC `DateTime`) | |
| `last_used_at` | timestamp, null | |
| `revoked_at` | timestamp, null | |
| `created_at` | timestamp | |

`api_token_workspaces` (child of `ApiToken`, through its repository): `(token_id, workspace_id)` primary key, FKs to
`api_tokens` and `workspaces`, both `ON DELETE CASCADE`, index on `workspace_id`. Empty when `all_workspaces`.

Entity rules: `Revoke(now)`, `IsActive(now)` (not revoked, not expired), `RecordUse(now)` (only when the last write is
older than one minute), name length constants shared by EF, validator and guard. `docs/database.md` gets the ERD and
the indexes with the queries they serve.

## Components

| Layer | Type | Role |
|---|---|---|
| Domains | `ApiToken`, `ApiTokenScopes`, `IApiTokenRepository` | `FindByHashAsync`, `ListForUserAsync`, `ListAllAsync` (admin), `CountActiveForUserAsync`, `NameExistsAsync`, `ListUnrevokedForUserAsync` (the service revokes each: revoking is an entity rule) |
| Contracts | `CreateApiTokenRequest(Name, Scopes, AllWorkspaces, WorkspaceIds, ExpiresInDays)`, `ApiTokenResponse` (no secret), `CreatedApiTokenResponse` (adds `Token`, only here) | |
| Application | `IApiTokenService` (create, list own, revoke own; admin list and revoke), validator, `ApiTokenErrors`; `IApiTokenAuthenticator.AuthenticateAsync(token)` → `Result<TokenIdentity>` (user id, email, roles, token id, scopes, workspace ids or all) | The MCP host only sees this port |
| Infra | `ApiTokenService`, `ApiTokenAuthenticator` (hash → repository → active? → user exists (failed-login lockout does not refuse a token: anyone who knows the email can trigger it) → roles via `UserManager` → `RecordUse`), `ApiTokenRepository`, EF configuration | |
| Infra (change) | `AccountRecoveryService.ResetPasswordAsync` revokes all the user's tokens in its unit of work, audits `token.revoke_all` | |
| Mcp | `ApiTokenAuthenticationHandler` (scheme `ApiToken`) builds the principal: `NameIdentifier`, `Name`, roles, plus `timeops:token_id`, `timeops:scope` (one per scope), `timeops:workspace` (one per id) or `timeops:all_workspaces`. Claim types are constants. `McpCaller` (scoped) answers `HasScope`, `CanAccess(workspaceId)` and resolves a workspace slug for tools | `HttpCurrentActor` reads `NameIdentifier`: audit gets the user with no change |
| Api | `ApiTokenEndpoints`: `GET/POST /api/v1/auth/tokens`, `DELETE /api/v1/auth/tokens/{id}`; `GET /api/v1/admin/tokens`, `DELETE /api/v1/admin/tokens/{id}` (`SystemAdmin` policy). Cookie only | Creating a token needs a signed-in session, never a token |

`TimeOps.Mcp` now references Application (and Contracts): allowed by `AGENTS.md`.

## Clients

| Client | Works with PATs | How |
|---|---|---|
| Claude Code | yes | `claude mcp add --transport http timeops <url>/mcp --header "Authorization: Bearer <token>"` or `.mcp.json` `headers` with `${TIMEOPS_MCP_TOKEN}` |
| VS Code / Copilot, kagent, MCP Inspector | yes | `headers` in their MCP configuration (kagent: a `RemoteMCPServer` with the header from a Kubernetes Secret) |
| claude.ai custom connectors (web, Desktop, mobile) | yes | Connector settings → **Request headers**: `Authorization: Bearer <token>`. Claude connects **from Anthropic's cloud**: `/mcp` must be reachable over public HTTPS on port 443 (published outbound ranges `160.79.104.0/21`, `153.61.208.0/20` for an optional allowlist) |
| ChatGPT (developer mode, apps) | **no** | Offers only OAuth or no authentication, never a custom key. Needs TimeOps as an OAuth authorization server (PKCE S256, Dynamic Client Registration or CIMD, sign-in and consent pages, `/.well-known` metadata). Later: an OAuth grant would issue an ordinary `api_tokens` row (same user, scopes, workspaces), so authentication does not change |

### Exposing `/mcp` on the internet (operator's choice)

TimeOps does not forbid it. `docs/mcp.md` and the user guide describe:

- Exposing **only `/mcp`** where possible (an ingress path rule or a tunnel route), not the UI and `/api`.
- Optionally restricting the source IPs to the client's published ranges (Anthropic's above).
- Granting tokens for public clients the smallest set of workspaces and scopes, short expiry; `mcp:logs` only when
  needed.

## Tools and workspaces

- New tool `list_workspaces` (scope `mcp:read`): only the workspaces the token may access (slug, name).
- Every data tool takes a `workspace` argument (slug). Outside the token's workspaces → the same "workspace not found"
  error as a missing slug (no existence leak).
- Each tool declares its scope; a call without it returns an MCP error naming the missing scope.
- `server_info` and `ping` need only a valid token.

## UI

Settings → **Access tokens**:

- List: name, prefix, scopes, workspaces ("All" or names), created, expires, last used, status (active / expired /
  revoked). Revoke button with confirmation.
- Create dialog: name; workspaces (radio "Selected workspaces" with a multi-select, or "All workspaces"); scopes
  (checkboxes, `mcp:read` on by default, `mcp:logs` off with a warning that log output is sent to the AI provider);
  expiry (select, 90 days default).
- After create: the token once, copy button, "you will not see it again", and ready-to-paste snippets
  (`claude mcp add ... --header "Authorization: Bearer ..."`, `.mcp.json` with `${TIMEOPS_MCP_TOKEN}`).
- System admins: an "All users" tab (same list plus owner, revoke).

`docs/ui.md` and `docs/user-guide/` get the page; `docs/api/auth.md` the endpoints and error codes.

## Errors (`ApiTokenErrors`)

`API_TOKEN_NOT_FOUND` (404, also for another user's token), `API_TOKEN_NAME_TAKEN` (409), `API_TOKEN_LIMIT_REACHED` (409),
`API_TOKEN_WORKSPACE_NOT_FOUND` (400, a selected workspace does not exist), validation (400: unknown scope, expiry not in
the list, no workspace selected without "all", name length).

Authentication failures (unknown, expired, revoked token, user gone) are all a plain 401 with
`WWW-Authenticate: Bearer`, no reason given; the reason is logged at debug level with the token id only.

## Tests (SQLite and Postgres)

- Service: create returns the token once and stores only the hash; list never returns it; name taken; limit 50;
  unknown workspace; validation cases; revoke own; revoke another user's → 404; admin list and revoke.
- Authentication on `/mcp`: valid token → tools; expired, revoked, unknown, malformed → 401; cookie only → 401;
  user locked out by failed logins → still authenticates.
- Workspaces: selected token sees only its workspaces in `list_workspaces`; a tool on another workspace → not found;
  "all" sees every workspace; deleting a workspace removes it from the token.
- Scopes: a logs tool without `mcp:logs` → error.
- Reset password revokes every token of that user, not others'; audit `token.revoke_all`.
- Audit: create and revoke entries name the user, never the token or hash.
- `last_used_at` written once within a minute (fake `TimeProvider`).
- Rate limit: after the configured number of failed attempts from one client, 429; a valid token from another client still works; the window resets (fake `TimeProvider`).

## Out of scope

- Tokens on `/api` (CLI decision).
- Write tools and `mcp:write`.
- OAuth / Dynamic Client Registration for remote hosts (claude.ai, ChatGPT).
- Workspace membership itself (`workspace_members`): this design only intersects with it when it exists.
- OAuth authorization server for ChatGPT (see "Clients"); the token tables are ready for it.
- Rate limiting of successful calls (per token quotas).

## Order of work

1. Domain, EF configuration, migrations (both providers), `docs/database.md`.
2. `IApiTokenService` + endpoints + tests; reset-password revocation.
3. `IApiTokenAuthenticator` + `ApiToken` scheme in `TimeOps.Mcp`, failed-attempt rate limit, `McpCaller`, `list_workspaces`; remove
   `McpApiKeyHandler` and `Mcp:ApiKey` (options, example settings, `docs/mcp.md`).
4. UI page (generated types from OpenAPI), user guide.
