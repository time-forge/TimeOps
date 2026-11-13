# Environments (level 1): design

Status: agreed 2026-11-13 (`docs/application-delivery.md` "Environments and promotion"). Level 2 (promotion) is a
later spec.

## Goal

Applications of a workspace are labelled with a stage the user names (`dev`, `staging`, `prod`, `N8n dev env`), so they
can be filtered, protected and kept in the right place. One chart already serves every stage (one application per stage,
own secret groups and values); this adds the stage itself, rules about where each stage may run, and a confirmation
for protected stages. Nothing about how a run deploys changes.

## Decisions

- **The workspace is the project.** Environments belong to a workspace; no project level.
- **Name**: free text, 1–100 characters, trimmed, unique per workspace ignoring case (`normalized_name`). Renaming is
  allowed (nothing references the name).
- **Order**: `sort_order`, the promotion path (dev → staging → prod) and the list order. New environments go last;
  a reorder call sets the whole order.
- **Colour**: a theme tone `muted | info | success | warning | danger` (the UI's `ToneBadge`, follows light / dark),
  default `muted`, or a picked `#rrggbb` (changed 2026-11-13: a `ColorPicker` with Presets and Custom tabs).
- **Protected**: apply and uninstall runs of its applications need the environment's name typed to confirm
  (`StartAppRunRequest.ConfirmEnvironment`, compared ignoring case). Plan runs never need it. Later: approvals.
- **An application picks at most one environment** (`applications.environment_id`, nullable; existing applications
  have none). It can change on update (a label, not part of the snapshot).
- **Rules** (children of an environment, replaced as a whole like secret group scopes): cluster (null = any) +
  namespace pattern (`NamespacePatterns`, same syntax as scopes) + mode:
  - `default`: the application form pre-fills this environment for a matching place.
  - `only`: a matching place accepts only this environment (several `only` rules matching → any of their
    environments). Creating or updating an application there with another environment, or none, is refused
    (`ENVIRONMENT_NOT_ALLOWED`). "One cluster per environment" = cluster X, `*`, `only`.
  - Match endpoint answers the form: the default for a place = the matching `default` rule with the most specific
    pattern (no `*` beats `*`-containing, then the longer pattern), ties by environment order; plus the allowed set from
    `only` rules (empty = any).
  - Rules are checked when an application is saved, not when a rule changes: existing applications that break a new
    `only` rule stay as they are (shown as a warning on the environment page: `violations` count).
- **Secret group scopes** gain an optional environment: a scope matches when cluster, namespace pattern **and**
  environment (null = any) match. The application's environment is used on save and at run, like today's checks.
- **Deleting an environment**: its applications keep running and lose the label (FK `SET NULL` on
  `applications.environment_id`); the user is responsible (decided 2026-11-13). Refused while a secret group scope
  names it (`ENVIRONMENT_IN_USE`, names the groups), because dropping that scope would widen where secrets may go.
- **C# name `AppEnvironment`** (avoids `System.Environment`); tables, API and UI say `environments`.
- **Secret "save and apply"** (sequencer) starts runs with `ConfirmEnvironment` set to the environment's name: the
  user chose those applications in the dialog, where applications of protected environments are unchecked by default
  and marked.

## Data

| Table | Columns |
|---|---|
| `environments` (new) | `id`, `workspace_id` (FK cascade), `name` (100), `normalized_name` (100, unique per workspace), `description` (500), `sort_order` (int), `color` (string 20), `protected` (bool), audit columns. Alternate key `(workspace_id, id)`. Index `(workspace_id, sort_order)` (list) |
| `environment_rules` (new) | `id`, `workspace_id`, `environment_id` (composite FK → environments, cascade), `cluster_id` (nullable; composite FK → clusters, cascade), `namespace_pattern` (63), `mode` (`default` \| `only`). Indexes: `(workspace_id, environment_id)` (FK, children), `(workspace_id, cluster_id)` (FK) |
| `applications` | `environment_id` nullable, **single-column** FK → `environments.id`, `ON DELETE SET NULL` (a composite FK cannot set only one column to null; tenant checked by the service). Index `(workspace_id, environment_id)` (list filter) |
| `secret_group_scopes` | `environment_id` nullable, composite FK `(workspace_id, environment_id)` → environments, cascade (deletion refused while used) |

Limits: 50 environments per workspace, 50 rules per environment.

## API (`/api/v1/workspaces/{ws}/environments`)

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/` | `EnvironmentResponse[]` by order | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/{id}` | `EnvironmentResponse` | 404 `ENVIRONMENT_NOT_FOUND` |
| POST | `/` | `CreateEnvironmentRequest { name, description?, color?, protected, rules? }` | 400 `VALIDATION_FAILED` / `ENVIRONMENT_LIMIT`, 404 `CLUSTER_NOT_FOUND`, 409 `ENVIRONMENT_NAME_TAKEN` |
| PUT | `/{id}` | `UpdateEnvironmentRequest { name, description?, color?, protected, rules? }` (rules null = keep) | as POST + 404 `ENVIRONMENT_NOT_FOUND` |
| PUT | `/order` | `ReorderEnvironmentsRequest { ids }` (every environment exactly once) → `EnvironmentResponse[]` | 400 `ENVIRONMENT_ORDER_INVALID` |
| DELETE | `/{id}` | 204 | 404, 409 `ENVIRONMENT_IN_USE` |
| GET | `/match?clusterId&namespace` | `EnvironmentMatchResponse { defaultEnvironmentId?, allowedEnvironmentIds }` | 400 `VALIDATION_FAILED` |

`EnvironmentResponse { id, name, description, color, protected, sortOrder, rules [{ clusterId, clusterName, namespacePattern, mode }], applicationCount, violations, createdAt, updatedAt }`.

Applications: `CreateAppRequest` / `UpdateAppRequest` gain `environmentId?`; `AppResponse` / `AppSummaryResponse`
gain `environmentId`, `environmentName`, `environmentColor`, `environmentProtected`; `AppListRequest` gains
`environmentId?` (filter). `StartAppRunRequest` gains `confirmEnvironment?`. New errors:
`ENVIRONMENT_NOT_ALLOWED` (400), `ENVIRONMENT_CONFIRMATION_REQUIRED` (400). `SecretGroupScopeRequest` /
`SecretGroupScopeResponse` gain `environmentId` (+ `environmentName`).

Audit (category `environment`): `environment.create` / `.update` / `.delete` / `.reorder`; details name, protected,
rule count, never more.

## UI

- Menu: **Applications → Environments** becomes a page (no longer Soon).
- Environments page: ordered list (colour badge, name, description, protected lock, rules summary, application
  count, violations warning), move up / down, New / Edit dialog (name, description, colour, protected, rule rows:
  cluster "Any cluster" or one, namespace pattern, Default / Only), delete with type-to-confirm.
- Applications list: Environment column (badge) and filter.
- Application form: Environment select, pre-filled from `/match` when cluster or namespace changes (unless the user
  picked one), only allowed environments offered when an `only` rule matches.
- Apply / Uninstall on a protected application: the confirm dialog asks for the environment's name.
- Secret group dialog: each scope row gets an environment select (Any environment / one). Secret "save and apply":
  protected applications unchecked by default, with a lock.

## Not in level 1

Promotion, clone to environment, environment badges on runs and audit, approvals, environments in the CLI.
