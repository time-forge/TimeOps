# Workspaces API

The tenant: every server, cluster, application, secret and run belongs to one workspace. The UI shows the workspace in
its address (`/w/{slug}/…`; `docs/superpowers/specs/2026-12-20-workspace-url-design.md`); the Api takes the id. All
routes need a session (`docs/api/auth.md`). A workspace the user has no role in answers 404, like one that does not exist.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces` | `WorkspaceResponse[]` the user has a role in (system admins: all), by name | |
| GET | `/api/v1/workspaces/{ws}` | `WorkspaceResponse` | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/api/v1/workspaces` | `CreateWorkspaceRequest { name, slug?, description? }` → `WorkspaceResponse`. System admins. An empty slug is made from the name (accents removed, `-2`, `-3` … when taken); the default variable group is created with it | 400 `VALIDATION_FAILED`, 403, 409 `WORKSPACE_SLUG_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}` | `UpdateWorkspaceRequest { name, slug, description? }` → `WorkspaceResponse`. Permission `workspace.edit`. A new slug breaks old UI links (`/w/{old}`) | 400 `VALIDATION_FAILED`, 403 `WORKSPACE_PERMISSION_REQUIRED`, 404 `WORKSPACE_NOT_FOUND`, 409 `WORKSPACE_SLUG_TAKEN` / `WORKSPACE_DEFAULT_SLUG` |
| DELETE | `/api/v1/workspaces/{ws}` | 204. System admins. Removes everything TimeOps keeps for the workspace (cascade) and its fetched Git repositories; what runs on servers and clusters is not touched | 403, 404 `WORKSPACE_NOT_FOUND`, 409 `WORKSPACE_LAST` / `WORKSPACE_DEFAULT` |

- Name: 1–200 characters, no control or format characters. Slug: `^[a-z](?:[a-z0-9-]*[a-z0-9])?$`, at most 63, stored
  lowercase. Description: at most 1000.
- `WorkspaceResponse { id, name, slug, description, createdAt, updatedAt, role }`: `role` is the user's role in it by
  name (`admin`, `user`, an added role), `admin` for system admins.
- **The default workspace** is the one with slug `default` (created on the first start; an address without `/w/…` opens
  it). It cannot be deleted (`WORKSPACE_DEFAULT`) and its slug cannot change (`WORKSPACE_DEFAULT_SLUG`); its name and
  description can. The last workspace cannot be deleted either (`WORKSPACE_LAST`, checked first).
- **Audit** (category `workspace`, target `Workspace` = its id; `WorkspaceAudit`): `workspace.create` (details `slug`) and
  `workspace.update` (details `changed` = the fields that changed, `slug`, `previousName` / `previousSlug` when those changed;
  the description is only named, never copied; a save that changes nothing is not recorded) go to the workspace's own trail,
  its Audit log page. `workspace.delete` (details `slug`) is installation-level (no workspace), because that trail can no
  longer be opened. Refused requests are not recorded.
