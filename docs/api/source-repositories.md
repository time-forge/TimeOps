# Source repositories API

Git repositories connected to a workspace (`docs/superpowers/specs/2026-11-12-source-repositories-design.md`). The
token is **write-only**: stored only through `ISecretProtector`, never returned, logged or audited. Manual only: no
webhooks or polling yet.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/source-repositories` | `SourceRepositoryResponse[]` ordered by name | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/source-repositories/{id}` | `SourceRepositoryResponse` | 404 `SOURCE_REPOSITORY_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/source-repositories` | `CreateSourceRepositoryRequest { name, url, description?, authType, username?, token? }` → `SourceRepositoryResponse` | 400 `VALIDATION_FAILED` / `SOURCE_REPOSITORY_URL_INVALID` / `SOURCE_REPOSITORY_TOKEN_REQUIRED`, 404 `WORKSPACE_NOT_FOUND`, 409 `SOURCE_REPOSITORY_NAME_TAKEN` / `SOURCE_REPOSITORY_URL_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/source-repositories/{id}` | `UpdateSourceRepositoryRequest { url, description?, authType, username?, token? }` → `SourceRepositoryResponse`. `token` **null keeps** the stored token, a value replaces it; `authType: none` clears token and username. A changed connection clears the last test | 400 `VALIDATION_FAILED` / `SOURCE_REPOSITORY_URL_INVALID` / `SOURCE_REPOSITORY_TOKEN_REQUIRED`, 404 `SOURCE_REPOSITORY_NOT_FOUND`, 409 `SOURCE_REPOSITORY_URL_TAKEN` |
| DELETE | `/api/v1/workspaces/{ws}/source-repositories/{id}` | 204; the repository's cache entry is removed too | 404 `SOURCE_REPOSITORY_NOT_FOUND`, 409 `SOURCE_REPOSITORY_IN_USE` (names the applications whose source it is) |
| POST | `/api/v1/workspaces/{ws}/source-repositories/{id}/test` | `TestSourceRepositoryRequest { revision? }` → `SourceTestResponse`; the result is stored on the repository | 400 `VALIDATION_FAILED`, 404 `SOURCE_REPOSITORY_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/source-repositories/test` | `TestSourceConnectionRequest { url, authType, username?, token?, revision?, repositoryId? }` → `SourceTestResponse`; nothing stored. On edit, pass `repositoryId` and no token to use the stored token (only when `url` is the repository's own; another URL gets `TOKEN_REQUIRED`, so a stored token never goes to a host the caller picks) | 400 `VALIDATION_FAILED` / `SOURCE_REPOSITORY_URL_INVALID` / `SOURCE_REPOSITORY_TOKEN_REQUIRED`, 404 `WORKSPACE_NOT_FOUND` |

## Bodies

- `name`: lowercase letters, digits and `-`, starting and ending with a letter or digit, ≤ 63; never changes.
- `url`: `https://` (the Api's `Sources:AllowedSchemes`), no credentials, query or fragment, ≤ 500. Two spellings of the
  same repository (`.git`, trailing `/`, host case) are the same repository (`URL_TAKEN`).
- `authType`: `none` | `token`. `username` (≤ 200) empty = the host's default: `x-access-token` (github.com), `oauth2`
  (gitlab.com), `x-token-auth` (bitbucket.org), `git` otherwise. `token` ≤ 2000, no whitespace.
- `revision`: branch, tag, `refs/...` or a full commit SHA; empty = `HEAD` (the default branch).
- `SourceRepositoryResponse { id, name, url, description, authType, username, hasToken, lastTestedAt, lastTestOk,
  lastTestMessage, lastTestSha, createdAt, createdBy, updatedAt, updatedBy }` — no token field.
- `SourceTestResponse { ok, sha?, ref?, error?, testedAt }` — **200 for a failed test too** (`ok: false`):
  `error { kind, message }`, `kind` one of `authentication_failed`, `repository_not_found`, `revision_not_found`,
  `ambiguous_revision`, `unreachable`, `timed_out`, `git_missing`, `invalid_input`, `not_supported`, `failed`.
  `message` is git's text with credentials masked.

Audit: `source_repository.create` / `.update` / `.delete` (category `source_repository`; details `url`, `authType`,
`tokenChanged`).
