# Secret groups (design, 2026-11-12)

Workspace secrets get **groups** (`dev`, `production`, `shared`). An application attaches an ordered list of groups;
`${{ secrets.NAME }}` resolves from them, the last group holding the name wins. The same name may exist in several
groups with different values, so one chart / manifest serves every environment: only the attached groups change.
Plan context: `docs/application-delivery.md` ("Secret groups"). Prior art: variable groups of CI/CD tools,
secret-manager environments (ordered imports), configs and variable sets of release tools.

## Decisions

| Topic | Decision |
|---|---|
| Group | Belongs to a workspace. Name: lowercase letters, digits and `-`, starts and ends with a letter or digit, ≤ 63; unique in the workspace; **never renamed** (manifests will reference it). Description ≤ 500 |
| Default group | Every workspace has one group named `default`, whose id **is the workspace id** (created with the workspace and by the migration). It cannot be deleted |
| Provider | Column `provider`, one value today: `timeops` (values stored encrypted in TimeOps, as before). Azure Key Vault and others come later with their settings and credentials |
| Secret | Belongs to exactly one group; the name is unique **per group** (was: per workspace). Creating without a group uses `default` |
| Application | `app_secret_groups (app, group, position)`: ordered, 1–20 groups, no duplicates. New applications without groups get `[default]`; every existing application is attached to `[default]` by the migration |
| Resolution | One resolver for every caller: for each referenced name, the secret of the **last** attached group that has it; a name in no attached group is `APP_SECRET_UNKNOWN` (suggestions from the attached groups) |
| Scopes ("where it can be used") | `secret_group_scopes (group, cluster or any, namespace pattern)`. **No scope = usable anywhere** (today's behaviour). Otherwise the application's cluster + namespace must match one scope. Pattern: `*` is the only wildcard, anchored (`*-prd`, `team-*`, `*`). Checked when an application is saved and again when a run resolves secrets |
| Scope safety | A cluster referenced by a scope cannot be deleted (`CLUSTER_USED_BY_SECRET_GROUP`, checked by the service), so a restricted group never becomes unrestricted. The new foreign keys cascade in the database only so that deleting a workspace works on Postgres (which checks NO ACTION before the children's own cascade); every "cannot delete" rule is the service's. Changing a group's scopes so that an attached application no longer matches is refused (`SECRET_GROUP_SCOPE_EXCLUDES_APPS`) |
| Runs | The run snapshot carries the ordered group ids (re-runs and "Save and apply" use the snapshot's groups). The run records, per name, the **group and version** it applied (legacy `name → version` reads as the default group), so attaching, removing or reordering groups shows "needs apply" |
| In use | A secret is in use when an application **resolves it from its group** (not merely references its name). Delete is refused then; "Save and apply" lists those applications |
| Group delete | Refused for `default`, for a group with secrets (`SECRET_GROUP_NOT_EMPTY`) and for a group attached to an application (`SECRET_GROUP_IN_USE`) |
| Audit | `secret_group.create`, `secret_group.update` (description, scopes), `secret_group.delete` (category `workspace_secret`, names only) |
| Permissions | Who may see, edit or attach a group: later, with role permissions. Scopes are the "where", not the "who" |

## API

`/api/v1/workspaces/{workspaceId}/secret-groups`: `GET` (list with scopes, secret count, attached applications),
`POST` (`name`, `description`, `scopes`), `PUT /{id}` (`description`, `scopes`), `DELETE /{id}`. Secrets: `groupId` on
create (optional), `groupId` / `groupName` in responses. Applications: `secretGroupIds` (ordered, optional) on create /
update, `secretGroups` (id, name) in responses.

## Migration (both providers)

1. Create `secret_groups`; insert one `default` group per workspace with `id = workspace id`.
2. Add `workspace_secrets.group_id`, set it to the workspace id, make it required, FK `(workspace_id, group_id)`;
   replace the unique index `(workspace_id, name)` with `(workspace_id, group_id, name)`.
3. Create `secret_group_scopes` and `app_secret_groups`; attach every application to its workspace's default group.
4. Add `application_runs.secret_group_ids` (`[]` = the default group) and widen `secret_versions`.

Verified on databases at the previous migration **with data**, on SQLite and Postgres.

## Not in this change

Providers other than `timeops`, the manifest / CRD (`secretGroups:` in YAML), role permissions.
