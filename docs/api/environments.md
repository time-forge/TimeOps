# Environments API

Stages of a workspace (`dev`, `staging`, `prod`, any name) that applications are labelled with
(`docs/superpowers/specs/2026-11-13-environments-design.md`). The workspace is the project: there is no level above.
All routes need a session (`docs/api/auth.md`).

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/environments` | `EnvironmentResponse[]` in order | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/environments/{id}` | `EnvironmentResponse` | 404 `ENVIRONMENT_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/environments` | `CreateEnvironmentRequest { name, description?, color?, protected, rules? }` → `EnvironmentResponse` (placed last) | 400 `VALIDATION_FAILED` / `ENVIRONMENT_LIMIT`, 404 `WORKSPACE_NOT_FOUND` / `CLUSTER_NOT_FOUND`, 409 `ENVIRONMENT_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/environments/{id}` | `UpdateEnvironmentRequest { name, description?, color?, protected, rules? }` → `EnvironmentResponse`. `rules` **null keeps** the rules, `[]` removes them | 400 `VALIDATION_FAILED`, 404 `ENVIRONMENT_NOT_FOUND` / `CLUSTER_NOT_FOUND`, 409 `ENVIRONMENT_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/environments/order` | `ReorderEnvironmentsRequest { ids }` (every environment exactly once) → `EnvironmentResponse[]` | 400 `ENVIRONMENT_ORDER_INVALID` |
| DELETE | `/api/v1/workspaces/{ws}/environments/{id}` | 204. Its applications keep running, without an environment | 404 `ENVIRONMENT_NOT_FOUND`, 409 `ENVIRONMENT_IN_USE` (secret group scopes name it; the message lists the groups) |
| GET | `/api/v1/workspaces/{ws}/environments/match?clusterId&namespace` | `EnvironmentMatchResponse { defaultEnvironmentId?, allowedEnvironmentIds }` | 404 `WORKSPACE_NOT_FOUND` |

## Bodies

- `name`: free text, 1–100 characters after trimming; unique in the workspace ignoring case and surrounding spaces.
  Can be renamed. `description` ≤ 500.
- `color`: a theme tone `muted` (default) | `info` | `success` | `warning` | `danger` (follows light / dark), or a
  picked `#rrggbb` (stored lower case). Anything else: `VALIDATION_FAILED`.
- `protected`: apply and uninstall runs of its applications need `confirmEnvironment` = its name (ignoring case) on
  `POST .../applications/{id}/runs`; plan runs never do.
- `rules` (≤ 50): `{ clusterId?, namespacePattern, mode }`. `clusterId` null = any cluster. `namespacePattern` is a
  namespace name where `*` stands for any characters (`prd-*`, `*`). `mode`:
  - `default`: the application form pre-fills this environment there.
  - `only`: applications there must use one of the matching `only` environments (`ENVIRONMENT_NOT_ALLOWED` on save
    otherwise, including "no environment"). Checked when an application is saved, not when a rule changes.
- A workspace has at most 50 environments (`ENVIRONMENT_LIMIT`).
- `EnvironmentResponse { id, name, description, color, protected, sortOrder, rules [{ clusterId, clusterName,
  namespacePattern, mode }], applicationCount, violations, createdAt, updatedAt }`. `violations`: its applications
  sitting where an `only` rule refuses them (saved before the rule).
- Match: the default is the matching `default` rule with the most specific pattern (an exact namespace beats a
  pattern, then the longer fixed part, then a rule naming the cluster), ties by environment order;
  `allowedEnvironmentIds` empty = any.

## Error codes

| Code | Status | Meaning | UI |
|---|---|---|---|
| `ENVIRONMENT_NOT_FOUND` | 404 | Missing or in another workspace (also from applications and scopes naming it) | Not found / under the select |
| `ENVIRONMENT_NAME_TAKEN` | 409 | Name used (ignoring case) | Under **Name** |
| `ENVIRONMENT_IN_USE` | 409 | Secret group scopes name it | Alert naming the groups |
| `ENVIRONMENT_LIMIT` | 400 | 50 environments already | Alert |
| `ENVIRONMENT_ORDER_INVALID` | 400 | Reorder list is not every environment exactly once | Reload |
| `ENVIRONMENT_NOT_ALLOWED` | 400 | An `only` rule refuses this environment (or none) for the application's place | Under **Environment** |
| `ENVIRONMENT_CONFIRMATION_REQUIRED` | 400 | Apply / uninstall in a protected environment without its name typed | The confirm dialog |

## Audit

Category `environment`, target = the environment (reorder: the workspace). `environment.create` / `.update` (details
`protected`, `rules` count), `environment.delete`, `environment.reorder` (details `order`: ids).
