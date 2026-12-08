# Settings table: database-backed settings sections (design, 2026-12-08)

One table for every setting that moves out of appsettings, installation-wide or per workspace, instead of one entity
per feature.

## Problem

The Settings page will hold more and more values: today a workspace's navigation mode, later health checks,
monitoring, outbox, domains (now appsettings, `ISettingsService`). A table or entity per feature means a migration and
a repository each time.

## Decision

- **One table `settings`, one row per section and scope**, `value` = the JSON of the section's record.
  - `workspace_id` null = installation-wide; set = one workspace's.
  - A section = the record `ISettingsService` already returns per area (`HealthCheckSettings`, …): adding a field to the
    record needs no migration. Fields missing from a stored row take the section's default (merged field by field).
  - Read order: database → appsettings → defaults. A stored value that does not parse or fails the section's check
    is ignored (logged) and the defaults apply.
- **Not key-per-row** (no typing, one row per field) and **not a column per setting** (a migration each time).
- **Secrets never go in `value`**: a section stores a `credential_id` from the credential library.
- **`change_token`** (concurrency token, new on every save): the client sends back the token it read; a save based on
  an older read gets 409 `CONCURRENCY_CONFLICT` instead of overwriting someone else's change. No token = last save wins.
  The EF concurrency token also refuses two saves racing on the server.
- **Uniqueness**: NULLs never collide in a unique index (SQLite and Postgres), so two partial unique indexes:
  `(key) WHERE workspace_id IS NULL` and `(workspace_id, key) WHERE workspace_id IS NOT NULL`.
- **Audit**: category `settings`, action `settings.update`, details = names of the changed fields only.

## Code

| Piece | Where |
|---|---|
| `Setting` (aggregate: workspace id?, key, value, change token) | `Domains/Entities/Setting.cs` |
| `ISettingRepository` (`FindAsync(workspaceId?, key)`, `TrySaveAsync`) | Domains / `Infra/Repos` |
| `SettingSection<T>(Key, Scope, Defaults, IsValid?)`, the `SettingSections` catalog, `StoredSetting<T>` | `Application/Features/Settings/SettingSection.cs` |
| `ISettingValueService` (generic `GetAsync` / `SaveAsync`: merge, validate, token, audit) | Application / `Infra/Services/Settings` |
| `IWorkspaceSettingsService` (typed methods per workspace section, for endpoints) | Application / `Infra/Services/Settings` |
| `ISettingsService` (read path of workers; moves area by area onto `ISettingValueService`) | unchanged for now |

- Area services validate the request first (as every command), then call `ISettingValueService.SaveAsync`.
- Endpoints are typed per section (`/workspaces/{id}/settings/navigation`) so OpenAPI gives the UI real types;
  installation sections will get `/settings/{section}` behind `system admin`.
- Moving an appsettings area onto the table makes its `ISettingsService` method async: callers change once, per area.

## First section: `navigation` (workspace)

`NavigationSettings { runtimeMode: docker | kubernetes | all }`, default `docker`: most teams start with Docker; Kubernetes
menus are opt-in, so people who do not use clusters never see them. The global menu has one section per
runtime (`runtime` in `config/navigation.ts`); the mode hides the other runtime's section in the sidebar and the ⌘K
menu. It only shows or hides menus: routes, data and links keep working. Everyone reads it; `admin` / `system admin`
change it (Settings → Navigation). Api: `docs/api/settings.md`.

## Later

- Installation sections (health checks, monitoring, outbox, domains) move here one by one, with an admin page each.
- Overview widgets follow the runtime mode; a Docker host page with its own menu.
