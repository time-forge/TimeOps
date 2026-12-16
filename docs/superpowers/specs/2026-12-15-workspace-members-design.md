# Workspace members: design

Status: agreed and built 2026-12-15. Part 2 of SEC-30 (`docs/security.md`).

## Goal

Store which user belongs to which workspace and with which role, and have one place that answers "what is this user
here?". One existing check moves to it (the navigation setting), so the model is proven before every service uses it.

SEC-30 is done in parts. Creating users (from part 4) was moved before part 3 on 2026-12-15, with a warning in the
dialog until part 3 is done.

1. Remove the `dev` role (done).
2. **Workspace members (this document).**
3. Every service checks access, Files, the terminal, access tokens and MCP included, with a test for every denial.
4. Users page for system admins: create, lock and delete users, pick their workspaces and roles.

## Roles

> **Changed 2026-12-15:** roles stay fixed, but what `user` may do is data now: `workspace_members.role_id` points at
> `roles`, and `role_permissions` lists a role's permissions (`docs/database.md`).
>
> **Changed 2026-12-16:** system admins can add and delete roles (never rename one); the three below are system roles and stay
> (`docs/api/permissions.md`).
>
> **Part 3 built 2026-12-16:** endpoints declare their permission and services check only what depends on the request
> (`docs/api/permissions.md`). `WORKSPACE_ADMIN_REQUIRED` below is now `WORKSPACE_PERMISSION_REQUIRED`.

Three system roles. Nobody renames or removes one.

| Role | Where | Stored in |
|---|---|---|
| `system admin` | The whole installation | `roles` / `user_roles` (as today) |
| `admin` | One workspace | `workspace_members.role_id` → `roles` |
| `user` | One workspace | `workspace_members.role_id` → `roles` |

- A user has at most one role per workspace, and may have a different one in each.
- A system admin is `admin` in every workspace **without a member row**: new workspaces need no extra step.
- A user without a member row has no role in that workspace.
- Only system admins create workspaces and manage members (enforced in part 3, UI in part 4).

## Data

New table `workspace_members`:

| Column | Type | Null | Notes |
|---|---|---|---|
| `id` | uuid | no | PK, v7 |
| `workspace_id` | uuid | no | FK → `workspaces`, cascade |
| `user_id` | uuid | no | FK → `users`, cascade |
| `role_id` | uuid | no | FK → `roles`, restrict; the row of `admin` or `user` (fixed ids) |
| `created_at`, `created_by`, `updated_at`, `updated_by` | | | `AuditedEntity` columns |

| Index | Serves |
|---|---|
| unique `(workspace_id, user_id)` | One role per workspace; the role lookup; a workspace's members; the workspace FK |
| `user_id` | A user's workspaces; the user FK |

This replaces the sketch in `docs/database.md` (`owner | admin | member`, key on the pair, `joined_at`): the row is an
`AggregateRoot` like every other entity, and `created_at` is the joining time.

The same migration, on both providers, deletes the global roles `admin` and `user` from `roles`; their grants cascade.
Nothing is converted: the product has only ever created a user on the setup page, as `system admin`.

## Code

- **Domain:** `WorkspaceMember` (constructor, `ChangeRole`), `WorkspaceRoles` (`Admin`, `User`, `All`, their ids),
  `IWorkspaceMemberRepository`. `Roles` keeps only `SystemAdmin`.
- **Application / Infra:** `IWorkspaceAccessService.GetRoleAsync(workspaceId)` returns the current user's role in the
  workspace, or null. It is the only place that knows the system admin rule.
- **Read from the database on every check, never from the cookie.** The cookie is revalidated only every 5 minutes; a
  removed member must lose access at once.
- **Workers have no user.** They do not call this service: a run was allowed when it was started.

## What changes for callers

- `WorkspaceResponse` gains `role` (`admin`, `user` or null): the current user's role, for showing or hiding actions.
  The workspace list is still complete for everyone; part 3 filters it.
- Saving the navigation setting requires `admin` in **that** workspace. The check moves from the `Admin` policy to the
  service, which returns 403 `WORKSPACE_ADMIN_REQUIRED`; the policy is removed. Settings → General uses the
  workspace's `role` instead of the global roles.
- Nothing else changes. The first account stays `system admin` and works as before.

## Tests

On SQLite and Postgres:

- One row per user and workspace; the foreign key refuses any other role.
- Deleting a workspace or a user removes its members (`WorkspaceDeleteTests` is extended).
- Role lookup: system admin without a row, `admin`, `user`, no row, a role in another workspace.
- A changed or removed role counts on the next request of a session that is already open.
- Navigation setting: the workspace's admin saves; its `user`, and an admin of another workspace, get 403.
- Upgrade: the global `admin` and `user` roles are gone, `system admin` and its grant stay.

## Docs to update with the code

`AGENTS.md` (Auth row), `docs/database.md`, `docs/security.md` (SEC-30 progress), `docs/roadmap.md`,
`docs/api/auth.md`, `docs/api/settings.md`.

## Not now

Custom roles, invitations by email, groups, workspace admins adding members, member endpoints (part 4).
