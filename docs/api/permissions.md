# Permissions

Who may call what inside a workspace. The user's role in the workspace gives permissions (`Permissions`,
`role_permissions`); both are read from the database on every call, so a change counts at once.

| Check | Answer when it fails |
|---|---|
| The user has a role in the workspace (`system admin`: in every one) | 404 `WORKSPACE_NOT_FOUND`, the same as for a workspace that does not exist |
| The role holds the permission of the endpoint | 403 `WORKSPACE_PERMISSION_REQUIRED`; the message names the permission |

Every route under `/api/v1/workspaces/{ws}` can answer both; the other API pages do not repeat them. Reading needs only a
role, unless the table says otherwise. `GET /api/v1/workspaces` lists only workspaces the user has a role in. Creating and
deleting a workspace, and the instance domain, are for system admins (members get 403
`FORBIDDEN`, outsiders 404).

`admin` and `system admin` hold every permission. `user` holds the ones marked *default* until a system admin changes them. A role a system admin
adds starts with none.

| Permission | Needed for |
|---|---|
| `apps.deploy` (default) | Plan, apply, cancel; start, stop, restart a Docker application; deploy the version of an earlier pipeline run; restart or scale a workload of a Kubernetes application |
| `apps.deploy_protected` | In a protected environment, in addition: apply, uninstall, cancel (a plan needs only `apps.deploy`), start, stop, restart, scale; moving an application out of it; unprotecting or deleting the environment |
| `apps.edit` | Create, change, delete an application; start an uninstall |
| `builds.run` (default) | Start, cancel, repeat a build; start, cancel a pipeline run (one with a deploy step: `apps.deploy`, `variables.edit`, `apps.deploy_protected` too, as the step needs) |
| `pipelines.edit` | Create, change, delete a pipeline (running one: `builds.run`) |
| `repositories.edit` | Source repositories and their tests; a build from a directory of the TimeOps machine |
| `servers.edit` | Servers, connection tests, provisioning profiles and runs |
| `docker.edit` | Docker hosts, their proxy and addresses, containers, images, volumes, networks |
| `clusters.edit` | Clusters and every object on them, an application's included (edit, delete); restart or scale a workload that is not an application's |
| `domains.edit` | Domains of Docker applications, base domains, their checks |
| `environments.edit` | Environments and their rules |
| `terminal.use` | Open a shell on a server, in a pod or in a container |
| `files.use` | Server files, reading included |
| `secrets.reveal` | Values: a cluster Secret's data or YAML, a stored value of a Docker template |
| `secrets.edit` | Workspace secrets and groups; a cluster Secret's values (with `secrets.reveal`, because the answer holds them; through its YAML also with `clusters.edit`) |
| `variables.edit` | Workspace variables (their groups: `secrets.edit`). Reading them, values included, needs only a role |
| `credentials.edit` | Credentials |
| `workspace.edit` | Name, slug and settings of the workspace |

## Roles

The same in every workspace. **System admins only** (policy `SystemAdmin`); everyone else gets 403 `FORBIDDEN`.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/admin/roles` | `RoleResponse[]`: system roles, then the others by name | |
| POST | `/api/v1/admin/roles` | `CreateRoleRequest` → `RoleResponse` | 400 `VALIDATION_FAILED`, 409 `ROLE_NAME_TAKEN` |
| GET | `/api/v1/admin/roles/{roleId}` | `RoleResponse` | 404 `ROLE_NOT_FOUND` |
| DELETE | `/api/v1/admin/roles/{roleId}` | 204 | 404 `ROLE_NOT_FOUND`, 409 `ROLE_IN_USE`, 409 `ROLE_IS_SYSTEM` |
| GET | `/api/v1/admin/roles/{roleId}/permissions` | `RolePermissionsResponse` | 404 `ROLE_NOT_FOUND` |
| PUT | `/api/v1/admin/roles/{roleId}/permissions` | `UpdateRolePermissionsRequest` → `RolePermissionsResponse` | 400 `VALIDATION_FAILED`, 404 `ROLE_NOT_FOUND`, 409 `ROLE_PERMISSIONS_CHANGED`, 409 `ROLE_PERMISSIONS_FIXED` |

- **System roles** (`system admin`, `admin`, `user`) are never deleted. The two admin roles hold every permission
  and cannot be changed (`ROLE_PERMISSIONS_FIXED`); the permissions of `user` can.
- `RoleResponse`: `id`, `name`, `isSystem`, `holdsEveryPermission`, `isWorkspaceRole` (can be given in a workspace; false for
  `system admin`), `userCount` (users holding it, each counted once).
- `CreateRoleRequest`: `name`, trimmed: letters A to Z, words separated by one space or hyphen, at most 64 characters, unique
  ignoring case. A new role has no permissions: its users may only read.
- A role is given to a user by its name (`docs/api/users.md`). That is why a name never changes: create
  another role instead. A role somebody holds cannot be deleted: give them another one first.
- `RolePermissionsResponse`: `permissions` (what the role holds), `available` (every permission there is).
- `UpdateRolePermissionsRequest`: `permissions`, each known and sent once. It **replaces** the whole list; an empty one
  leaves reading only. 409 when another save changed the same permissions at the same moment; nothing is written then.
- Audited (category `auth`, installation-level) as `role.create`, `role.delete` and
  `role.permissions_update` (with `granted` and `removed`); saving without a change writes nothing.
- Taking `terminal.use` away closes every open terminal of everyone who holds the role in some workspace, also one they
  opened in a workspace where they have another role; they can open that one again.

## Details

- **Save and apply** (`POST /secrets/{id}/apply`) needs `secrets.edit` and `apps.deploy`; for a variable
  (`POST /variables/{id}/apply`) `variables.edit` and `apps.deploy`. Applications in a protected
  environment are `skipped` with the reason when the user lacks `apps.deploy_protected`.
- **Protected environments guard deploys made through TimeOps**, not every way to touch the workload. `clusters.edit`,
  `docker.edit`, `domains.edit` and `terminal.use` act on the cluster or host itself and reach protected applications too:
  give them only to people you would let deploy there.
- **Every member reads configuration and logs**: compose files, YAML, Helm values, run and container logs. A password typed
  into them is visible to all; put it in a workspace secret. `apps.edit` can also read a secret indirectly, by deploying
  an application that prints it.
- **Refreshing a Docker application** reads its containers and needs only a role.
- **Hubs** check the same: terminals answer with the error code, live logs fail the call with `CODE: message`. A viewer
  already subscribed to a run keeps receiving it until the run ends or the page closes, even when the role is taken away.
- **Access tokens** never reach further than their user: a workspace the user has no role in is refused when the token is
  created (400 `API_TOKEN_WORKSPACE_NOT_FOUND`) and invisible to every MCP tool.
