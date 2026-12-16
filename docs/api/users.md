# Users API

Who can sign in, and with which roles. **System admins only** (policy `SystemAdmin`); everyone else gets 403
`FORBIDDEN`. Roles: `docs/superpowers/specs/2026-12-15-workspace-members-design.md`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/admin/users` | `UserResponse[]`, every user by email | |
| POST | `/api/v1/admin/users` | `CreateUserRequest` → `UserResponse` | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND`, 404 `ROLE_NOT_FOUND` |
| PUT | `/api/v1/admin/users/{userId}/roles` | `UpdateUserRolesRequest` → `UserResponse` | 400 `VALIDATION_FAILED`, 404 `USER_NOT_FOUND`, 404 `WORKSPACE_NOT_FOUND`, 404 `ROLE_NOT_FOUND`, 409 `USER_OWN_ROLES` |

- `CreateUserRequest`: `email` (unique, ignoring case), `password` (at least 8 characters with upper and lower case, a
  digit and a symbol), `isSystemAdmin`, `workspaces` (`[{ workspaceId, role }]`, `role` by its exact name: `admin`, `user` or an added role). Either
  `isSystemAdmin` with no workspaces, or at least one workspace with one role each.
- `UpdateUserRolesRequest`: `isSystemAdmin`, `workspaces`, same rules. It **replaces** every role the user has, in one
  save, and counts from the user's next request, open sessions included. Nobody changes their own roles
  (`USER_OWN_ROLES`), so a system admin remains, except when the last two demote each other at the same moment (not
  guarded). Audited as `user.roles_update`.
- `UserResponse`: `id`, `email`, `isSystemAdmin`, `workspaces` (`workspaceId`, `name`, `role`), `createdAt`. A system
  admin has no workspaces listed: it is an admin in every one.
- The system admin types the password and hands it over; TimeOps sends no email and does not ask for a new one at the first
  sign-in. The password is never returned, logged or audited.
- The user and its roles are saved together. Audited as `user.create` (category `auth`, installation-level).

Not there yet: locking and deleting users. A forgotten password is reset on the host
(`docs/api/auth.md`).

Changing roles closes the user's open terminals. What a role allows, and adding roles: `docs/api/permissions.md`.
