# Source repositories API

Git repositories connected to a workspace (`docs/superpowers/specs/2026-11-12-source-repositories-design.md`). A
private repository logs in with a **library credential** of kind `token` or `username_password`
(`docs/api/credentials.md`); the repository holds only its `credentialId`. Manual only: no webhooks or polling yet.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/source-repositories` | `SourceRepositoryResponse[]` ordered by name | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/source-repositories/{id}` | `SourceRepositoryResponse` | 404 `SOURCE_REPOSITORY_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/source-repositories` | `CreateSourceRepositoryRequest { name, url, description?, credentialId? }` → `SourceRepositoryResponse` | 400 `VALIDATION_FAILED` / `SOURCE_REPOSITORY_URL_INVALID` / `CREDENTIAL_KIND_NOT_SUPPORTED`, 404 `WORKSPACE_NOT_FOUND` / `CREDENTIAL_NOT_FOUND`, 409 `SOURCE_REPOSITORY_NAME_TAKEN` / `SOURCE_REPOSITORY_URL_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/source-repositories/{id}` | `UpdateSourceRepositoryRequest { url, description?, credentialId? }` → `SourceRepositoryResponse`. `credentialId` null = public. A changed URL or credential clears the last test | 400 `VALIDATION_FAILED` / `SOURCE_REPOSITORY_URL_INVALID` / `CREDENTIAL_KIND_NOT_SUPPORTED`, 404 `SOURCE_REPOSITORY_NOT_FOUND` / `CREDENTIAL_NOT_FOUND`, 409 `SOURCE_REPOSITORY_URL_TAKEN` |
| DELETE | `/api/v1/workspaces/{ws}/source-repositories/{id}` | 204; the repository's cache entry is removed too | 404 `SOURCE_REPOSITORY_NOT_FOUND`, 409 `SOURCE_REPOSITORY_IN_USE` (names the applications whose source it is) |
| POST | `/api/v1/workspaces/{ws}/source-repositories/{id}/test` | `TestSourceRepositoryRequest { revision? }` → `SourceTestResponse`; the result is stored on the repository | 400 `VALIDATION_FAILED`, 404 `SOURCE_REPOSITORY_NOT_FOUND` / `CREDENTIAL_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/source-repositories/test` | `TestSourceConnectionRequest { url, credentialId?, revision? }` → `SourceTestResponse`; nothing stored | 400 `VALIDATION_FAILED` / `SOURCE_REPOSITORY_URL_INVALID` / `CREDENTIAL_KIND_NOT_SUPPORTED`, 404 `WORKSPACE_NOT_FOUND` / `CREDENTIAL_NOT_FOUND` |

## Bodies

- `name`: lowercase letters, digits and `-`, starting and ending with a letter or digit, ≤ 63; never changes.
- `url`: `https://` (the Api's `Sources:AllowedSchemes`), no credentials, query or fragment, ≤ 500. Two spellings of the
  same repository (`.git`, trailing `/`, host case) are the same repository (`URL_TAKEN`).
- `credentialId`: a library credential of this workspace, kind `token` (its `username` empty = the host's default:
  `x-access-token` for github.com, `oauth2` for gitlab.com, `x-token-auth` for bitbucket.org, `git` otherwise) or
  `username_password`. Null = public repository. The credential's secret is sent to the repository's own URL only.
- `revision`: branch, tag, `refs/...` or a full commit SHA; empty = `HEAD` (the default branch).
- `SourceRepositoryResponse { id, name, url, description, credentialId, credentialName, lastTestedAt, lastTestOk,
  lastTestMessage, lastTestSha, createdAt, createdBy, updatedAt, updatedBy }` — no secret.
- `SourceTestResponse { ok, sha?, ref?, error?, testedAt }` — **200 for a failed test too** (`ok: false`):
  `error { kind, message }`, `kind` one of `authentication_failed`, `repository_not_found`, `revision_not_found`,
  `ambiguous_revision`, `unreachable`, `timed_out`, `git_missing`, `invalid_input`, `not_supported`, `failed`.
  `message` is git's text with credentials masked.

Audit: `source_repository.create` / `.update` / `.delete` (category `source_repository`; details `url`,
`credentialId`).

`SOURCE_REPOSITORY_TOKEN_REQUIRED` is no longer returned (kept in the catalog: codes never change once released).

**Text fields** (SEC-54): `description` (create, update) hold no control, invisible or text-direction character (`U+202E`, zero-width,
NUL; line breaks and tabs only in descriptions); else 400 `VALIDATION_FAILED` with the field.
