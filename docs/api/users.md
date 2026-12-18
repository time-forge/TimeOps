# Users API

Who can sign in, and with which roles. **System admins only** (policy `SystemAdmin`); everyone else gets 403
`FORBIDDEN`. Roles: `docs/superpowers/specs/2026-12-15-workspace-members-design.md`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/admin/users` | `UserResponse[]`, every user by email | |
| POST | `/api/v1/admin/users` | `CreateUserRequest` → `UserResponse` | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND`, 404 `ROLE_NOT_FOUND` |
| PUT | `/api/v1/admin/users/{userId}/roles` | `UpdateUserRolesRequest` → `UserResponse` | 400 `VALIDATION_FAILED`, 404 `USER_NOT_FOUND`, 404 `WORKSPACE_NOT_FOUND`, 404 `ROLE_NOT_FOUND`, 409 `USER_OWN_ROLES` |
| POST | `/api/v1/admin/users/{userId}/lock` | → 204 | 404 `USER_NOT_FOUND`, 409 `USER_OWN_ACCOUNT` |
| POST | `/api/v1/admin/users/{userId}/unlock` | → 204 | 404 `USER_NOT_FOUND` |
| DELETE | `/api/v1/admin/users/{userId}/two-factor` | → 204 | 404 `USER_NOT_FOUND`, 409 `USER_OWN_TWO_FACTOR` |
| DELETE | `/api/v1/admin/users/{userId}` | → 204 | 404 `USER_NOT_FOUND`, 409 `USER_OWN_ACCOUNT` |

- `CreateUserRequest`: `email` (unique, ignoring case; no control, invisible or text-direction characters, as in first-run setup), `password` (at least 8 characters with upper and lower case, a
  digit and a symbol), `isSystemAdmin`, `workspaces` (`[{ workspaceId, role }]`, `role` by its exact name: `admin`, `user` or an added role). Either
  `isSystemAdmin` with no workspaces, or at least one workspace with one role each.
- `UpdateUserRolesRequest`: `isSystemAdmin`, `workspaces`, same rules. It **replaces** every role the user has, in one
  save, and counts from the user's next request, open sessions included. Nobody changes their own roles
  (`USER_OWN_ROLES`), so a system admin remains, except when the last two demote each other at the same moment (not
  guarded). Audited as `user.roles_update`.
- `UserResponse`: `id`, `email`, `isSystemAdmin`, `workspaces` (`workspaceId`, `name`, `role`), `createdAt`, `lockedAt` (null = may sign in), `twoFactorEnabled`. A system
  admin has no workspaces listed: it is an admin in every one.
- The system admin types the password and hands it over; TimeOps sends no email and does not ask for a new one at the first
  sign-in. The password is never returned, logged or audited.
- The user and its roles are saved together. Audited as `user.create` (category `auth`, installation-level).

A forgotten password is reset on the host (`docs/api/auth.md`).

## Lock and delete

Design: `docs/superpowers/specs/2026-12-16-lock-delete-users-design.md`. Both count from the user's next request: every
signed-in request and every hub call with a workspace checks that the user exists and is not locked, and answers 401
otherwise. Their open terminals close. Runs already started go on.

- **Lock** keeps roles and access tokens; the tokens are refused until **unlock**, and the user signs in again. Sign-in
  answers 403 `AUTH_ACCOUNT_LOCKED`, only for the right password. It is not the five-minute lockout after wrong passwords
  (`AUTH_LOCKED_OUT`), which access tokens ignore. Repeating a lock or unlock changes nothing.
- **Delete** removes the roles and access tokens too, and cannot be undone. The audit log and "created by" keep the name.
- Nobody locks or deletes their own account, so a system admin remains, except when the last two do it to each other at
  the same moment (not guarded). After a lock, `reset-password` on the host unlocks.
- Limit: a page that is already open keeps receiving the live updates it subscribed to until it reconnects (SEC-24).
- Audited as `user.lock`, `user.unlock`, `user.delete`.

## Reset two-factor authentication

For a user who lost phone and recovery codes (`docs/api/auth.md`, SEC-22). Removes the authenticator key and the recovery
codes: the password alone signs the user in until they set it up again. The admin neither learns nor changes the password.

- The user's sessions end within 5 minutes and their open terminals close. Access tokens, which need no code, keep working.
- The five-minute lockout after wrong passwords or codes (`AUTH_LOCKED_OUT`) is not cleared: it ends by itself.
- While two-factor is off, nothing happens (204). Nobody resets their own: the account page asks for the password and a code.
- Audited as `user.two_factor_reset`.

Changing roles closes the user's open terminals. What a role allows, and adding roles: `docs/api/permissions.md`.
