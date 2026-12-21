# Auth API

Cookie authentication (ASP.NET Core Identity). Every `/api/v1` endpoint requires a signed-in user unless marked
**anonymous** below. The session cookie `timeops.auth` is `HttpOnly` and `SameSite=Strict`; the frontend sends it
automatically (same origin). Over HTTPS its name is `__Host-timeops.auth` and it is `Secure`: browsers then accept it from
TimeOps' own host only, so an app on a sibling domain cannot set it, and the plain name is not read. Whether a request
is HTTPS is known only from a trusted proxy ([Behind a proxy](../releases.md#behind-a-proxy)). Responses use the standard envelope ([API errors](../developer-guide/conventions.md#api-errors)).

## Endpoints

| Method | Route | Auth | Success | Errors |
|---|---|---|---|---|
| GET | `/api/v1/auth/setup` | anonymous | `200 { needsSetup }` — true while no user exists | |
| POST | `/api/v1/auth/setup` | anonymous | `200 CurrentUserResponse` + cookie; the user gets role `system admin` | 400 `VALIDATION_FAILED`, 409 `AUTH_SETUP_COMPLETED` |
| POST | `/api/v1/auth/login` | anonymous | `200 CurrentUserResponse` + cookie (persistent 14 days when `rememberMe`) | 400 `VALIDATION_FAILED`, 401 `AUTH_INVALID_CREDENTIALS`, 401 `AUTH_TWO_FACTOR_REQUIRED`, 401 `AUTH_TWO_FACTOR_INVALID`, 403 `AUTH_LOCKED_OUT`, 403 `AUTH_ACCOUNT_LOCKED` (right password, but locked by a system admin: `docs/api/users.md`), 403 `SECURITY_RULE_BLOCKED` (by a custom rule, as on every route: `docs/api/security-rules.md`), 429 `SECURITY_RULE_RATE_LIMITED` |
| POST | `/api/v1/auth/logout` | anonymous | `204`, cookie removed (also when the session already expired); with a valid session, the user's open terminals are closed first (`signed_out`, `docs/api/terminal.md`) | |
| GET | `/api/v1/auth/me` | signed in | `200 CurrentUserResponse` | 401 `UNAUTHORIZED`, 401 `AUTH_SESSION_EXPIRED` |
| PUT | `/api/v1/auth/password` | signed in | `ChangePasswordRequest` → `200 CurrentUserResponse` + renewed cookie | 400 `VALIDATION_FAILED`, 400 `AUTH_WRONG_PASSWORD`, 401 `AUTH_SESSION_EXPIRED`, 403 `AUTH_LOCKED_OUT` |

`CurrentUserResponse`: `{ id, email, roles: string[], createdAt, twoFactorSetupRequired }` (the last one:
[Required two-factor](#required-two-factor)). `roles` holds the
installation-wide role `system admin`, or nothing. The role in a workspace (`admin`, `user` or null) is `role` of
`WorkspaceResponse` (`GET /api/v1/workspaces`); a system admin is `admin` in every one. Endpoints for `system admin` only
read the role from the database on every request, never from the cookie, so losing the role counts at once.

## Sign-in rate limit

`POST /auth/login` accepts 20 attempts per minute and client address, right or wrong, whatever the account; then 429
`SECURITY_RULE_RATE_LIMITED` with `Retry-After`. An IPv6 client counts as its /64 network. The address is the real client's only when
the proxy is trusted: [Behind a proxy](../releases.md#behind-a-proxy). It adds to the lockout per account (5 wrong passwords, 5 minutes).

It is the system rule "Sign-in attempts" of the security rules: system admins change its numbers or switch it off without a
restart, and nobody can delete it ([security-rules.md](security-rules.md)).

## Change the own password

`ChangePasswordRequest`: `currentPassword`, `newPassword` (Identity's rules, different from the current one; errors on
`newPassword`). The caller's cookie is renewed and keeps "remember me"; every other session ends at its next stamp check,
within 5 minutes, and all the user's open terminals close (`signed_out`). Access tokens stay valid: revoke them in Settings.
A wrong current password counts towards the same lockout as sign-in. Audited as `user.password_change`.

## Two-factor authentication

Design: `docs/superpowers/specs/2026-12-17-two-factor-design.md`. Each user decides, unless it is
[required](#required-two-factor); codes of any TOTP app (RFC 6238).

| Method | Route (signed in) | Body → success | Errors besides 400 `VALIDATION_FAILED` and 401 |
|---|---|---|---|
| GET | `/api/v1/auth/two-factor` | → `{ enabled, enabledAt, recoveryCodesLeft, required }` | |
| POST | `/api/v1/auth/two-factor/setup` | `ConfirmTwoFactorRequest` → `{ key, uri }`; `uri` is the content of the QR code | 400 `AUTH_WRONG_PASSWORD`, 400 `AUTH_WRONG_CODE`, 403 `AUTH_LOCKED_OUT` |
| POST | `/api/v1/auth/two-factor/enable` | `{ code }` → `{ recoveryCodes }` + renewed cookie | 400 `AUTH_WRONG_CODE`, 403 `AUTH_LOCKED_OUT`, 409 `AUTH_TWO_FACTOR_SETUP_EXPIRED` |
| POST | `/api/v1/auth/two-factor/recovery-codes` | `ConfirmTwoFactorRequest` → `{ recoveryCodes }` | as setup, 409 `AUTH_TWO_FACTOR_OFF` |
| POST | `/api/v1/auth/two-factor/disable` | `ConfirmTwoFactorRequest` → 204 + renewed cookie | as setup, 409 `AUTH_TWO_FACTOR_OFF`, 409 `AUTH_TWO_FACTOR_MANDATORY` (required for this user; the code is not used up) |

- `ConfirmTwoFactorRequest`: `currentPassword` and, while two-factor is on, `code` (the app's) or `recoveryCode`, not both.
- **Sign-in:** the right password of a user with two-factor on answers 401 `AUTH_TWO_FACTOR_REQUIRED`. Send the same request
  again with `code` or `recoveryCode`; a wrong or used one answers 401 `AUTH_TWO_FACTOR_INVALID`.
- **Setup** lasts 10 minutes and changes nothing until `enable` gets the first right code. Setting up again keeps the old key
  working until then. `enable` returns 10 recovery codes, shown only then; they replace all earlier ones.
- A code counts for its 30 seconds and one step before and after, and only once: it and every earlier code
  stop working, so after a code of a phone whose clock is fast, the next one works. A recovery code works once.
- Wrong codes count towards the same lockout as wrong passwords. With two-factor on, only a password **with** a code clears
  the count: neither the password alone nor a password change does.
- `enable` and `disable` end the user's other sessions (within 5 minutes) and open terminals. Access tokens are not affected
  and need no code.
- A system admin resets it for a user who lost phone and recovery codes (`docs/api/users.md`).
- The key is stored encrypted, recovery codes as SHA-256. Audited as `user.two_factor_enable`, `user.two_factor_disable`,
  `user.recovery_codes_create`, `user.recovery_code_use`, never with a key or code.

### Required two-factor

System admins choose who must use it. The Api enforces it; the UI only leads to the setup page.

| Method | Route (system admins) | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/admin/settings/two-factor` | → `{ requiredFor, changeToken }` | 403 `FORBIDDEN` |
| PUT | `/api/v1/admin/settings/two-factor` | `{ requiredFor, changeToken? }` → the same | 400 `VALIDATION_FAILED`, 403 `FORBIDDEN`, 409 `AUTH_TWO_FACTOR_OWN_FIRST`, 409 `CONCURRENCY_CONFLICT` |

- `requiredFor`: `nobody` (default) | `system_admins` | `everyone`. The last two need two-factor on for the caller's own
  account. `changeToken` and audit (`settings.update`, key `two_factor`): `docs/api/settings.md`.
- A user it is required for and who has not set it up can sign in (`twoFactorSetupRequired: true`). Every other endpoint and
  hub answers 403 `AUTH_TWO_FACTOR_SETUP_REQUIRED`, except the anonymous ones and those marked `AllowWithoutTwoFactor`: the
  routes of this page. `/auth/tokens` is not one of them: an access token needs no code.
- It counts from the next request, also for sessions that are open. Saving closes the terminals of those who have to set it
  up first. A live run or build log they are already subscribed to goes on until the connection ends; a new one is refused.
- Access tokens are not affected.
- A stored value that cannot be read counts as `everyone`: a damaged row must not switch the protection off, and a system
  admin can still save the setting again after setting up two-factor.

## Password reset (host command, no endpoint)

A user who cannot sign in (forgotten password, the only admin locked out) is reset on the machine or container that runs
the Api, with the Api's own configuration and database. No HTTP endpoint exists: access to the host is the authorization.

```bash
TimeOps.Api reset-password --email <email>                       # asks twice, without echo
TimeOps.Api reset-password --email <email> --password-stdin      # scripts, `docker exec -i`
TimeOps.Api reset-password --email <email> --password-file <path> # a mounted Kubernetes Secret (distroless images)
dotnet run --project Src/TimeOps.Api -- reset-password --email <email>   # development
```

It applies Identity's password rules, clears the lockout and a system admin's lock, turns two-factor authentication off, and changes the security stamp (other sessions end at the next
stamp check, within 5 minutes), and records `user.password_reset` in the audit log (no actor, `via: command-line`).
Exit codes: `0` done, `1` failed (unknown email, rejected password, database not reachable or not migrated), `2` usage.
The command never migrates: start the Api once first. Service: `IAccountRecoveryService`; error `AUTH_USER_NOT_FOUND`
(404) only reaches the command's output.

## Access tokens (MCP)

Personal access tokens let an MCP client (Claude Code, a claude.ai connector, VS Code) call `/mcp` as the user who
created them, limited to the token's scopes and workspaces. Design: `docs/superpowers/specs/2026-11-26-api-tokens-design.md`.
These endpoints take the **session cookie only**; a token never manages tokens.

| Method | Route | Who | Result |
|---|---|---|---|
| `GET` | `/api/v1/auth/tokens` | Signed-in user | `ApiTokenResponse[]`, own tokens, newest first |
| `POST` | `/api/v1/auth/tokens` | Signed-in user | `CreatedApiTokenResponse`: the token **and its value, returned only here** |
| `DELETE` | `/api/v1/auth/tokens/{tokenId}` | Signed-in user | 204; idempotent; another user's token is 404 |
| `GET` | `/api/v1/admin/tokens` | `system admin` | `ApiTokenResponse[]` of every user, with `ownerEmail` |
| `DELETE` | `/api/v1/admin/tokens/{tokenId}` | `system admin` | 204; idempotent |

`CreateApiTokenRequest`: `name` (1–100, trimmed; unique among the user's active tokens; no control, invisible or
text-direction characters), `scopes` (`mcp:read`,
`mcp:logs`), `allWorkspaces` **or** `workspaceIds` (at least one), `expiresInDays` (7, 30, 90, 180 or 365).
At most 50 active tokens per user. `ApiTokenResponse`: `id`, `name`, `displayPrefix` (first 12 characters),
`scopes`, `allWorkspaces`, `workspaces` (`id`, `name`), `status` (`active` | `expired` | `revoked`), `createdAt`,
`expiresAt`, `lastUsedAt`, `revokedAt`, `ownerEmail` (admin list only). Creating and revoking are audited
(`token.create`, `token.revoke`); a password reset revokes all of the user's tokens (`token.revoke_all`).

## Error codes

| Code | Status | Meaning | Client action |
|---|---|---|---|
| `UNAUTHORIZED` | 401 | No valid session on any protected endpoint | Go to `/login?redirect=<page>` |
| `FORBIDDEN` | 403 | Signed in, but the role is not allowed; or an unsafe request (POST/PUT/PATCH/DELETE) from another origin (`Sec-Fetch-Site` not `same-origin`); or any request to a hub (`/hubs/*`, the WebSocket handshake included) from another origin (`Sec-Fetch-Site` not `same-origin`, or without it an `Origin` whose host and port differ from `Host`) | Show "not allowed" |
| `AUTH_INVALID_CREDENTIALS` | 401 | Unknown email or wrong password (same answer for both) | Show the message on the login form |
| `AUTH_WRONG_PASSWORD` | 400 | `PUT /auth/password`: the current password is wrong | Show on the current password field |
| `SECURITY_RULE_RATE_LIMITED` | 429 | Too many requests from this client address ([security-rules.md](security-rules.md)); `Retry-After` = seconds to wait | Show the message; retry later |
| `AUTH_LOCKED_OUT` | 403 | 5 failed attempts; locked for 5 minutes | Show the message; retry later |
| `AUTH_SETUP_COMPLETED` | 409 | Setup was already done | Go to `/login` |
| `AUTH_SESSION_EXPIRED` | 401 | The cookie's user no longer exists | Go to `/login` |
| `AUTH_USER_NOT_FOUND` | 404 | `reset-password` only: no user has the email | Not returned by any endpoint |
| `API_TOKEN_NOT_FOUND` | 404 | No such access token (or another user's) | Refresh the list |
| `API_TOKEN_NAME_TAKEN` | 409 | An active token of the user has this name | Show on the name field |
| `API_TOKEN_LIMIT_REACHED` | 409 | 50 active tokens already | Revoke one first |
| `API_TOKEN_WORKSPACE_NOT_FOUND` | 400 | A selected workspace does not exist | Refresh the workspace list |

Password rules (Identity defaults, minimum length 8): at least one digit, one lower-case and one upper-case letter
and one symbol. Violations come back as `VALIDATION_FAILED` with `details.password`; a rejected email (e.g. already
used) with `details.email`. Password checks run one at a time, so concurrent guesses all count towards the lockout.
