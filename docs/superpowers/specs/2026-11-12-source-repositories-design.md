# Source repositories (design, 2026-11-12)

Step 2 of "Git source" (`docs/application-delivery.md`, Order item 5): connect Git repositories to a workspace so the
engine `TimeOps.Sources` (step 1, `2026-11-12-sources-engine-design.md`) can fetch them. Step 3 (deploy from Git)
uses what this step stores. Manual only: no webhooks, no polling.

## Scope

| In this step | Later |
|---|---|
| `source_repositories` (URL + optional token, encrypted), CRUD API, Repositories page | Credential templates by URL prefix (one token for `https://github.com/my-org/`) |
| "Test connection" for a saved repository and for an unsaved form | SSH deploy keys, GitHub App, Helm / OCI repositories on the same page |
| Engine wiring in the Api (`Sources` options, `GitSources` singleton) | CLI host |
| Cache cleanup: hourly worker; repository delete → `RemoveAsync`; workspace delete → `RemoveScopeAsync` | Owner check against application runs (step 3 creates the first snapshots) |

## Model

`SourceRepository` (aggregate, table `source_repositories`):

| Field | Notes |
|---|---|
| `Id`, `WorkspaceId` | composite alternate key `(workspace_id, id)` for later FKs (applications → repository) |
| `Name` | same rule as secret group names (`^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$`, ≤ 63), unique per workspace, never changes |
| `Url` | as entered, ≤ 500; `NormalizedUrl` (engine's `SourceLocation.NormalizedUrl`, ≤ 500) unique per workspace: the same repository is connected once |
| `Description` | ≤ 500 |
| `AuthType` | `none` \| `token` |
| `Username` | ≤ 200, plain text (not a secret); empty = host default (engine `EffectiveUsername`) |
| `TokenCiphertext` | `ISecretProtector`, purpose `source-token`, ≤ 4000; never returned, logged or audited |
| `LastTestedAt`, `LastTestOk`, `LastTestMessage` (≤ 500), `LastTestSha` (≤ 64) | result of the last saved test |
| audit columns | `AggregateRoot` |

The Domain cannot reference the engine: the service parses the URL with `SourceLocation.Parse` (scope = workspace id,
`Sources:AllowedSchemes`) and passes `Url` + `NormalizedUrl` to the entity.

## API (`/api/v1/workspaces/{ws}/source-repositories`)

| Method | Route | Notes |
|---|---|---|
| GET | `/` | list (by name); response has `hasToken`, never the token |
| GET | `/{id}` | one |
| POST | `/` | create: `name`, `url`, `description`, `authType`, `username`, `token` |
| PUT | `/{id}` | update `url`, `description`, `authType`, `username`; `token`: **null keeps** the stored token, a value replaces it; `authType = none` clears it |
| DELETE | `/{id}` | deletes the row, then the cache entry (`ISourceCache.RemoveAsync`) |
| POST | `/{id}/test` | resolves `HEAD` (or `revision`) with the stored credentials; stores the result on the row |
| POST | `/test` | same for an unsaved form (`url`, `authType`, `username`, `token`); nothing stored |

Test result (200 for both outcomes, so the form shows it inline): `ok`, `sha`, `ref`, `error` (`kind` from
`SourceErrorKind` in snake case + engine message, masked). Error codes (`SOURCE_REPOSITORY_*`): `NOT_FOUND`,
`NAME_TAKEN`, `URL_TAKEN`, `URL_INVALID` (400, engine `InvalidInput` on the URL), `TOKEN_REQUIRED` (token auth
without a stored or given token). Audit: `source_repository.create` / `.update` / `.delete` (details: `url`, `authType`,
`tokenChanged`; never the token).

## Engine wiring

- `SourcesOptions` bound from section `Sources` with `ValidateOnStart` (`Validate()`); `CacheDirectory` default
  `<content root>/data/sources` when empty (relative paths resolve against the content root).
- `GitSources` registered once as `ISourceFetcher` and `ISourceCache` (singleton).
- `SourceCacheWorker` (Api): `PruneAsync` at start and every hour. Owner check: every owner counts as active in this
  step (no snapshots exist yet; work directories still go after `MaxWorkAgeHours`). Step 3 answers from the run table.
- Workspace delete calls `RemoveScopeAsync(workspaceId)` after the database delete; failures are logged, not
  returned (the cache is disposable).

## UI

Settings-level page **Repositories** (`/repositories`, sidebar "Delivery" section, icon `GitBranch`): table (name,
URL, auth, last test with time and short SHA), create / edit dialog (name, URL, description, auth: None / Token,
username with the host default as placeholder, token as password input; on edit "leave empty to keep"), **Test
connection** button in the dialog (unsaved form) and per row (saved), delete with confirmation.

## Docs in the same change

`docs/database.md` (ERD, table, indexes), `docs/api/source-repositories.md`, `docs/user-guide/repositories.md`
(token per host: GitHub fine-grained PAT Contents:Read, GitLab `read_repository`, Bitbucket access token,
Azure DevOps PAT Code:Read), `docs/application-delivery.md` step 2 marked built.

## Left to the builder

Component split in the UI, exact copy, test file layout.
