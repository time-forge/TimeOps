# Secrets API

Workspace secrets that applications reference as `${{ secrets.NAME }}`
(`docs/superpowers/specs/2026-11-11-workspace-secrets-design.md`). Values are **write-only**: stored only through
`ISecretProtector`, never returned, logged or stored in a run. Every secret belongs to a **variable group**
(`docs/superpowers/specs/2026-11-12-secret-groups-design.md`); a name is unique per group, so `DB_PASSWORD` can hold
another value in `dev` and `production`. Groups also hold **variables** (`docs/api/variables.md`); the UI calls them
**variable groups**. Applications attach groups in order and resolve each name from the **last**
attached group holding it.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/secrets` | `WorkspaceSecretResponse[]` ordered by name | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/secrets` | `CreateSecretRequest { name, value, description?, groupId? }` → `WorkspaceSecretResponse` (`groupId` null = the default group) | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` / `VARIABLE_GROUP_NOT_FOUND`, 409 `SECRET_NAME_TAKEN` (in that group; also when another spelling normalizes to the same name) |
| PUT | `/api/v1/workspaces/{ws}/secrets/{id}` | `UpdateSecretRequest { value?, description? }` → `WorkspaceSecretResponse`. A value increments `version`; `null` keeps the value; `description` replaces (null clears) | 400 `VALIDATION_FAILED`, 404 `SECRET_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/secrets/{id}` | 204 | 404 `SECRET_NOT_FOUND`, 409 `SECRET_IN_USE` (names the applications that **resolve** this secret, through their source or through the rendered chart of their last successful apply; a secret shadowed by a later group of every application using the name is not in use; Docker applications whose compose file resolves it count too, `docs/api/docker.md`) |
| POST | `/api/v1/workspaces/{ws}/secrets/{id}/apply` | `ApplySecretRequest { appIds }` → `SecretApplyResultResponse[]` (request order). "Save and apply": each application re-runs its **last successful apply** (its snapshot, current secret values; unapplied edits of the application are not shipped; picking an application of a protected environment here is its confirmation, so the UI leaves those unchecked by default). One application per cluster at a time: the first free cluster item starts now, the others start as runs end | 400 `VALIDATION_FAILED` (empty, more than 100), 404 `SECRET_NOT_FOUND` |

## Bodies

- `SecretApplyResultResponse { appId, appName, status, runId?, reason? }` — `status`: `started` (`runId` = the
  application run), `pending` (waits for its cluster; starts when the cluster's current run ends), `skipped` (`reason`:
  never applied, not deployed any more, does not use this secret, not found, listed twice, or the run could not
  start). Follow started runs with the application runs API.

- `name`: normalized to **UPPER_SNAKE_CASE**: trimmed, `-`, spaces and `.` become `_`, repeated `_` collapse, upper
  case; must then match `^[A-Z][A-Z0-9_]{0,99}$` (ASCII, starts with a letter). Names never change (delete and create).
- `value`: not empty, ≤ 32000 UTF-8 bytes, stored byte for byte (never trimmed: leading spaces and final newlines of
  keys and certificates are kept). Unpaired UTF-16 surrogates are refused.
- `WorkspaceSecretResponse { id, name, description, version, createdAt, createdBy, updatedAt, updatedBy, usedBy, groupId, groupName }` —
  `usedBy: [{ appId, appName, clusterName, appliedVersion }]` lists the applications that resolve this secret (they
  reference the name and no later attached group holds it) and the version of **this** secret their last successful
  apply used (`null`: not applied with it yet). "Save and apply" skips applications that do not resolve it. There is no
  value field.

## Variable groups

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/variable-groups` | `VariableGroupResponse[]` ordered by name | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/variable-groups` | `CreateVariableGroupRequest { name, description?, scopes? }` → `VariableGroupResponse` | 400 `VALIDATION_FAILED` / `VARIABLE_GROUP_CLUSTER_UNKNOWN`, 404 `WORKSPACE_NOT_FOUND`, 409 `VARIABLE_GROUP_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/variable-groups/{id}` | `UpdateVariableGroupRequest { description?, scopes? }` → `VariableGroupResponse` (replaces the description; `scopes` replaces the scopes, `[]` = anywhere, **omitted / null keeps them**; the name never changes) | 400 `VALIDATION_FAILED` / `VARIABLE_GROUP_CLUSTER_UNKNOWN`, 404 `VARIABLE_GROUP_NOT_FOUND`, 409 `VARIABLE_GROUP_SCOPE_EXCLUDES_APPS` (an attached application would no longer match: names them; any scope excludes the Docker applications that attach the group, which accept only groups without scopes for now) |
| DELETE | `/api/v1/workspaces/{ws}/variable-groups/{id}` | 204 | 404 `VARIABLE_GROUP_NOT_FOUND`, 409 `VARIABLE_GROUP_DEFAULT` / `VARIABLE_GROUP_NOT_EMPTY` (holds secrets or variables) / `VARIABLE_GROUP_IN_USE` (attached to applications or Docker applications: names them) |

- `name`: lowercase letters, digits and `-`, starting and ending with a letter or digit, ≤ 63, unique in the workspace;
  never changes (manifests will reference it).
- Every workspace has a **default** group named `default` whose `id` is the workspace id (`isDefault: true`); it
  cannot be deleted. Secrets and applications created without a group use it.
- `scopes: [{ clusterId?, namespacePattern, environmentId? }]` (≤ 50) — "where it can be used". Empty = anywhere.
  Otherwise an application may attach the group only when its cluster (`clusterId` null = any), namespace **and**
  environment (`environmentId` null = any, including none; `docs/api/environments.md`) match one scope. An unknown
  environment is 404 `ENVIRONMENT_NOT_FOUND`; an environment named by a scope cannot be deleted (`ENVIRONMENT_IN_USE`).
  `namespacePattern`: a namespace name where `*` matches any run of characters, matched against the whole name
  (`*-prd`, `team-*`, `*`). Checked when an application is saved (`APP_VARIABLE_GROUP_NOT_ALLOWED`) and again when a run
  resolves secrets (the run fails before connecting). A cluster named by a scope cannot be deleted
  (`CLUSTER_USED_BY_VARIABLE_GROUP`).
- `VariableGroupResponse { id, name, description, provider, isDefault, scopes: [{ clusterId, clusterName, namespacePattern, environmentId, environmentName }], secretCount, variableCount, usedBy: [{ appId, appName, namespace, clusterName }], createdAt, createdBy, updatedAt, updatedBy }`.
  `provider`: `timeops` (values stored in TimeOps); external stores (Azure Key Vault…) later.
- Create, update and delete are audited (`variable_group.create` / `update` / `delete`; scopes and names only).

**Text fields** (SEC-54): a secret's and a variable group's `description` (create, update) hold no control, invisible or text-direction character (`U+202E`, zero-width,
NUL; line breaks and tabs only in descriptions); else 400 `VALIDATION_FAILED` with the field.
