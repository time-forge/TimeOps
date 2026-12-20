# Variables API

Workspace variables that applications reference as `${{ vars.NAME }}`
(`docs/superpowers/specs/2026-12-20-workspace-variables-design.md`): configuration that is **not secret** (an API URL, a
log level, a public hostname). Values are stored in plain text, returned by the API, shown in logs and plans, and
recorded on each run. They live in the same groups as secrets (`docs/api/secrets.md` "Variable groups"; the UI calls them
**variable groups**) and resolve by the same rule: the **last** attached group holding the name wins.

`vars.NAME` finds only variables and `secrets.NAME` only secrets, so a variable and a secret may share a name.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/variables` | `WorkspaceVariableResponse[]` ordered by name | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/variables` | `CreateVariableRequest { name, value, description?, groupId? }` → `WorkspaceVariableResponse` (`groupId` null = the default group) | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND` / `VARIABLE_GROUP_NOT_FOUND`, 409 `VARIABLE_NAME_TAKEN` (in that group, after normalization) |
| PUT | `/api/v1/workspaces/{ws}/variables/{id}` | `UpdateVariableRequest { value?, description? }` → `WorkspaceVariableResponse`. `value` null keeps the value; `description` replaces (null clears) | 400 `VALIDATION_FAILED`, 404 `VARIABLE_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/variables/{id}` | 204 | 404 `VARIABLE_NOT_FOUND`, 409 `VARIABLE_IN_USE` (names the Kubernetes and Docker applications that resolve it) |
| POST | `/api/v1/workspaces/{ws}/variables/{id}/apply` | `ApplyVariableRequest { appIds }` → `SecretApplyResultResponse[]`. "Save and apply" exactly as for a secret (`docs/api/secrets.md`), in the same queue: one application per cluster at a time across both. Kubernetes applications only | 400 `VALIDATION_FAILED`, 404 `VARIABLE_NOT_FOUND` |

Reading needs a role in the workspace; create, update and delete need `variables.edit`, apply also `apps.deploy`
(`docs/api/permissions.md`). Groups are managed with `secrets.edit`.

## Bodies

- `name`: normalized and checked like a secret's name (UPPER_SNAKE_CASE, at most 100 characters); never changes.
- `value`: 1 to 4000 UTF-8 bytes, stored byte for byte. Refused: control characters other than tab and line feed
  (a carriage return too), unpaired surrogates, and any `${{`: a value is never resolved again.
- `description`: as a secret's (SEC-54).
- `WorkspaceVariableResponse { id, name, description, value, createdAt, createdBy, updatedAt, updatedBy, usedBy, groupId, groupName }`.
  `usedBy: [{ appId, appName, runtime: cluster | docker, location, appliedValue, environment }]` lists the applications
  that resolve this variable; `appliedValue` is the value of their last successful apply (null: not applied with it yet).

## Where a reference may stand

- **Helm values, compose files**: any string value, never a key.
- **YAML manifests and what a chart renders**: any string value (ConfigMap, `env[].value`, annotations, a Secret's
  `stringData`, or its `data` when the base64 text holds the reference, as `b64enc` writes it), except the object's identity (`apiVersion`, `kind`, `metadata.name`, `metadata.namespace`).
  A reference written as plain text in a Secret's `data` is refused: use `stringData`. The result is always a string, so a numeric field of a plain manifest (`replicas`) cannot take one.
- Not in a Docker template's inputs.
- `$${{` writes a literal `${{`.

An unknown name is refused on save (400 `APP_VARIABLE_UNKNOWN` / `DOCKER_APP_VARIABLE_UNKNOWN`, with the closest name);
at run it fails the run before anything is applied. A name only the rendered chart shows is found by the run.

## On applications and runs

- Applications (`docs/api/applications.md`, `docs/api/docker.md`) return `variableRefs` and `variablesChanged`: a
  referenced name now resolves to another group or value than the last successful apply used, or the references changed.
- Run details return `variables: [{ name, groupName, value }]`: what that run used.
- **Existing Secrets** keep the cluster's value per key, because charts generate passwords on every render. A plain YAML
  key with a variable is applied as written; in a chart's key only the variable's part is replaced (old value → new), and
  the key is kept when the parts cannot be told apart.
- **Restarts**: on Kubernetes the pod template gets `timeops.io/variables-checksum` when the workload reads a ConfigMap
  or Secret key holding a variable (a hash of the variables' values only); Docker services get the label `io.timeops.values-checksum` when they use an inline
  config holding a variable or a secret. The user guide has the details (`docs/user-guide/variables.md`).

Audited as `variable.create`, `variable.update`, `variable.delete` (category `workspace_secret`): group and name, never
the value.
