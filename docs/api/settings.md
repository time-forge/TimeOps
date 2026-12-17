# Settings API (database-backed sections)

Settings sections stored in the `settings` table (`docs/superpowers/specs/2026-12-08-settings-table-design.md`). Each
section has its own typed endpoint. All routes need a session (`docs/api/auth.md`). The installation's UI settings
(`GET /api/v1/settings/ui`) still come from appsettings.

| Method | Route | Who | Body → success | Errors |
|---|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/settings/navigation` | every member | `NavigationSettingsResponse { runtimeMode, changeToken }`; defaults and `changeToken: null` when never saved | 404 `WORKSPACE_NOT_FOUND` |
| PUT | `/api/v1/workspaces/{ws}/settings/navigation` | `workspace.edit` | `UpdateNavigationSettingsRequest { runtimeMode, changeToken? }` → `NavigationSettingsResponse` | 400 `VALIDATION_FAILED`, 403 `WORKSPACE_PERMISSION_REQUIRED`, 404 `WORKSPACE_NOT_FOUND`, 409 `CONCURRENCY_CONFLICT` |
| GET, PUT | `/api/v1/admin/settings/two-factor` | system admins | who must use two-factor authentication: `docs/api/auth.md` "Required two-factor" | |

- `runtimeMode`: `docker` (default) | `kubernetes` | `all`. `docker` hides the Kubernetes section of the menus,
  `kubernetes` the Docker section. It never hides data or refuses a call.
- `changeToken`: send back the token read with the settings. When someone saved since, the answer is 409
  `CONCURRENCY_CONFLICT` and nothing changes: reload and try again. Null or absent skips the check (the last save wins).
  Two first saves at once: the second gets 409 too.
- A change is audited: category `settings`, action `settings.update`, target key = the section (`navigation`), details
  `{ fields: [...] }` (names of the changed fields, never their values). Saving the value already stored records nothing.
