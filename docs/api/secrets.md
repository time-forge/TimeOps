# Secrets API

Workspace secrets that applications reference as `${{ secrets.NAME }}`
(`docs/superpowers/specs/2026-11-11-workspace-secrets-design.md`). Values are **write-only**: stored only through
`ISecretProtector`, never returned, logged or stored in a run.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/secrets` | `WorkspaceSecretResponse[]` ordered by name | 404 `WORKSPACE_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/secrets` | `CreateSecretRequest { name, value, description? }` → `WorkspaceSecretResponse` | 400 `VALIDATION_FAILED`, 404 `WORKSPACE_NOT_FOUND`, 409 `SECRET_NAME_TAKEN` (also when another spelling normalizes to the same name) |
| PUT | `/api/v1/workspaces/{ws}/secrets/{id}` | `UpdateSecretRequest { value?, description? }` → `WorkspaceSecretResponse`. A value increments `version`; `null` keeps the value; `description` replaces (null clears) | 400 `VALIDATION_FAILED`, 404 `SECRET_NOT_FOUND` |
| DELETE | `/api/v1/workspaces/{ws}/secrets/{id}` | 204 | 404 `SECRET_NOT_FOUND`, 409 `SECRET_IN_USE` (names the applications) |
| POST | `/api/v1/workspaces/{ws}/secrets/{id}/apply` | `ApplySecretRequest { appIds }` → `SecretApplyResultResponse[]` (request order). "Save and apply": each application re-runs its **last successful apply** (its snapshot, current secret values; unapplied edits of the application are not shipped). One application per cluster at a time: the first free cluster item starts now, the others start as runs end | 400 `VALIDATION_FAILED` (empty, more than 100), 404 `SECRET_NOT_FOUND` |

## Bodies

- `SecretApplyResultResponse { appId, appName, status, runId?, reason? }` — `status`: `started` (`runId` = the
  application run), `pending` (waits for its cluster; starts when the cluster's current run ends), `skipped` (`reason`:
  never applied, not deployed any more, does not use this secret, not found, listed twice, or the run could not
  start). Follow started runs with the application runs API.

- `name`: normalized to **UPPER_SNAKE_CASE**: trimmed, `-`, spaces and `.` become `_`, repeated `_` collapse, upper
  case; must then match `^[A-Z][A-Z0-9_]{0,99}$` (ASCII, starts with a letter). Names never change (delete and create).
- `value`: not empty, ≤ 32000 UTF-8 bytes, stored byte for byte (never trimmed: leading spaces and final newlines of
  keys and certificates are kept). Unpaired UTF-16 surrogates are refused.
- `WorkspaceSecretResponse { id, name, description, version, createdAt, createdBy, updatedAt, updatedBy, usedBy }` —
  `usedBy: [{ appId, appName, clusterName, appliedVersion }]` lists the applications referencing the secret and the
  version their last successful apply used (`null`: not applied with it yet). There is no value field.
