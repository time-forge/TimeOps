# Environments API

Stages of a workspace (`dev`, `staging`, `prod`, any name) that applications are labelled with
(`docs/superpowers/specs/2026-11-13-environments-design.md`; Docker applications:
`2026-12-09-docker-app-environments-design.md`). One list for every runtime: Kubernetes and Docker applications pick
from the same environments. The workspace is the project: there is no level above.
All routes need a session (`docs/api/auth.md`).

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/environments` | `EnvironmentResponse[]` in order | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/environments/{id}` | `EnvironmentResponse` | 404 `ENVIRONMENT_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/environments` | `CreateEnvironmentRequest { name, description?, color?, protected, rules? }` → `EnvironmentResponse` (placed last) | 400 `VALIDATION_FAILED` / `ENVIRONMENT_LIMIT`, 404 `WORKSPACE_NOT_FOUND` / `CLUSTER_NOT_FOUND` / `DOCKER_HOST_NOT_FOUND`, 409 `ENVIRONMENT_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/environments/{id}` | `UpdateEnvironmentRequest { name, description?, color?, protected, rules? }` → `EnvironmentResponse`. `rules` **null keeps** the rules, `[]` removes them | 400 `VALIDATION_FAILED`, 404 `ENVIRONMENT_NOT_FOUND` / `CLUSTER_NOT_FOUND` / `DOCKER_HOST_NOT_FOUND`, 409 `ENVIRONMENT_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/environments/order` | `ReorderEnvironmentsRequest { ids }` (every environment exactly once) → `EnvironmentResponse[]` | 400 `ENVIRONMENT_ORDER_INVALID` |
| DELETE | `/api/v1/workspaces/{ws}/environments/{id}` | 204. Its applications keep running, without an environment | 404 `ENVIRONMENT_NOT_FOUND`, 409 `ENVIRONMENT_IN_USE` (variable group scopes name it; the message lists the groups) |
| GET | `/api/v1/workspaces/{ws}/environments/match?clusterId&namespace` | `EnvironmentMatchResponse { defaultEnvironmentId?, allowedEnvironmentIds }` | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/environments/match/docker-host?dockerHostId` | `EnvironmentMatchResponse` for a Docker host (Docker app form) | 404 `WORKSPACE_NOT_FOUND` |

## Bodies

- `name`: free text, 1–100 characters after trimming; unique in the workspace ignoring case and surrounding spaces.
  Can be renamed. `description` ≤ 500.
- `color`: a theme tone `muted` (default) | `info` | `success` | `warning` | `danger` (follows light / dark), or a
  picked `#rrggbb` (stored lower case). Anything else: `VALIDATION_FAILED`.
- `protected`: apply and uninstall runs of its applications need `confirmEnvironment` = its name (ignoring case) on
  `POST .../applications/{id}/runs` and `POST .../docker-apps/{id}/runs` (and `DELETE .../docker-apps/{id}?uninstall=true`);
  plan runs never do.
- `rules` (≤ 50): `{ target?, clusterId?, dockerHostId?, namespacePattern, mode }`. `target` `cluster` (default) or
  `docker_host`. A `cluster` rule: `clusterId` null = any cluster, `namespacePattern` a namespace name where `*` stands
  for any characters (`prd-*`, `*`), no `dockerHostId`. A `docker_host` rule: `dockerHostId` null = any Docker host,
  no `clusterId`, `namespacePattern` `*` (a host has no namespaces). Anything else: `VALIDATION_FAILED`. A rule never
  matches a place of the other target. `mode`:
  - `default`: the application form pre-fills this environment there.
  - `only`: applications there must use one of the matching `only` environments (`ENVIRONMENT_NOT_ALLOWED` on save
    otherwise, including "no environment"). Checked when an application is saved, not when a rule changes.
- A workspace has at most 50 environments (`ENVIRONMENT_LIMIT`).
- `EnvironmentResponse { id, name, description, color, protected, sortOrder, rules [{ clusterId, clusterName,
  namespacePattern, mode, target, dockerHostId, dockerHostName }], applicationCount, violations, createdAt, updatedAt,
  dockerApplicationCount }`. `applicationCount`: its Kubernetes applications; `dockerApplicationCount`: its Docker
  applications. `violations`: its applications (both runtimes) sitting where an `only` rule refuses them (saved before
  the rule).
- Match: the default is the matching `default` rule with the most specific pattern (an exact namespace beats a
  pattern, then the longer fixed part, then a rule naming the cluster or Docker host), ties by environment order;
  `allowedEnvironmentIds` empty = any.

## Error codes

| Code | Status | Meaning | UI |
|---|---|---|---|
| `ENVIRONMENT_NOT_FOUND` | 404 | Missing or in another workspace (also from applications and scopes naming it) | Not found / under the select |
| `ENVIRONMENT_NAME_TAKEN` | 409 | Name used (ignoring case) | Under **Name** |
| `ENVIRONMENT_IN_USE` | 409 | Variable group scopes name it | Alert naming the groups |
| `ENVIRONMENT_LIMIT` | 400 | 50 environments already | Alert |
| `ENVIRONMENT_ORDER_INVALID` | 400 | Reorder list is not every environment exactly once | Reload |
| `ENVIRONMENT_NOT_ALLOWED` | 400 | An `only` rule refuses this environment (or none) for the application's place (cluster + namespace, or Docker host) | Under **Environment** |
| `ENVIRONMENT_CONFIRMATION_REQUIRED` | 400 | Apply / uninstall in a protected environment without its name typed | The confirm dialog |

## Audit

Category `environment`, target = the environment (reorder: the workspace). `environment.create` / `.update` (details
`protected`, `rules` count), `environment.delete`, `environment.reorder` (details `order`: ids).

**Text fields** (SEC-54): `name` and `description` (create, update) hold no control, invisible or text-direction character (`U+202E`, zero-width,
NUL; line breaks and tabs only in descriptions); else 400 `VALIDATION_FAILED` with the field.
