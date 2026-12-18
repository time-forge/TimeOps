# Credentials API

The workspace **credential library** (`docs/superpowers/specs/2026-11-13-credentials-design.md`): named logins that
servers and Git repositories pick (later registries, webhooks). Secrets are **write-only**: stored only through
`ISecretProtector` (purpose `credential`), never returned, logged or audited. All routes need a session
(`docs/api/auth.md`).

Kinds and who accepts them:

| Kind | Secret | Servers | Git repositories |
|---|---|---|---|
| `username_password` | `username` + `password` | yes (logs in as the server's own SSH username; the credential's username is not used) | yes (HTTPS basic auth) |
| `ssh_key` | `privateKey` + `passphrase?` | yes | no (HTTPS only for now) |
| `token` | `token` + `username?` (empty = the Git host's default) | no | yes |

A credential typed into the server form **without a name** is private to that server: it is not part of the library
(not listed, `CREDENTIAL_NOT_FOUND` here) and is deleted with its last server. The workspace's **TimeOps key** is
listed (`isWorkspaceKey: true`, name `TimeOps key`) but read only.

| Method | Route | Body → success | Errors |
|---|---|---|---|
| GET | `/api/v1/workspaces/{ws}/credentials` | `CredentialResponse[]`: the TimeOps key first, then by name; each with `usedBy` | 404 `WORKSPACE_NOT_FOUND` |
| GET | `/api/v1/workspaces/{ws}/credentials/{id}` | `CredentialResponse` | 404 `CREDENTIAL_NOT_FOUND` |
| POST | `/api/v1/workspaces/{ws}/credentials` | `CreateCredentialRequest { name, kind, description?, username?, password?, token?, privateKey?, passphrase? }` → `CredentialResponse` | 400 `VALIDATION_FAILED` / `CREDENTIAL_INVALID_KEY`, 404 `WORKSPACE_NOT_FOUND`, 409 `CREDENTIAL_NAME_TAKEN` |
| PUT | `/api/v1/workspaces/{ws}/credentials/{id}` | `UpdateCredentialRequest { description?, username?, password?, token?, privateKey?, passphrase? }` → `CredentialResponse`. The name and kind never change. The kind's secret field **null or empty keeps** the stored secret; a value replaces it | 400 `VALIDATION_FAILED` / `CREDENTIAL_INVALID_KEY` / `CREDENTIAL_USERNAME_REQUIRED`, 404 `CREDENTIAL_NOT_FOUND`, 409 `CREDENTIAL_WORKSPACE_KEY` |
| DELETE | `/api/v1/workspaces/{ws}/credentials/{id}` | 204 | 404 `CREDENTIAL_NOT_FOUND`, 409 `CREDENTIAL_IN_USE` (names the servers and repositories) / `CREDENTIAL_WORKSPACE_KEY` |

The UI filters the list by the kinds a consumer accepts (no query parameter).

## Bodies

- `name` ≤ 200, unique in the workspace (shared with server credential names). `description` ≤ 500.
- `username` ≤ 200: required for `username_password`; optional for `token`; ignored for `ssh_key`.
- `password` ≤ 1000. `token` ≤ 2000, no whitespace. `privateKey` (OpenSSH or PEM) ≤ 8000, `passphrase` ≤ 500.
- Create requires the kind's secret (`VALIDATION_FAILED` otherwise); fields of other kinds are ignored.
- `passphrase` is read only together with a new `privateKey` (it belongs to the key): to change it, send the key again.
- `CredentialResponse { id, name, kind, description, username, isWorkspaceKey, keyAlgorithm, keyFingerprint,
  publicKey, lastUsedAt, createdAt, updatedAt, usedBy }` — no secret field. `keyFingerprint` (`SHA256:…`) and
  `keyAlgorithm` for `ssh_key`; `publicKey` for the TimeOps key only.
- `usedBy`: `CredentialUsageResponse { type: server | source_repository, id, name }[]`.

## Error codes

| Code | Status | Meaning | UI |
|---|---|---|---|
| `CREDENTIAL_NOT_FOUND` | 404 | Missing, private to a server, or in another workspace (also from server and repository requests naming it) | Under the picker |
| `CREDENTIAL_NAME_TAKEN` | 409 | Name used in this workspace | Under **Name** |
| `CREDENTIAL_IN_USE` | 409 | Servers or repositories still use it | Alert; delete is disabled while `usedBy` is not empty |
| `CREDENTIAL_KIND_NOT_SUPPORTED` | 400 | A server or repository was given a kind it cannot use (e.g. a token for a server) | Under the picker |
| `CREDENTIAL_INVALID_KEY` | 400 | The private key cannot be read, or the passphrase is wrong | Under **Private key** |
| `CREDENTIAL_WORKSPACE_KEY` | 409 | The TimeOps key cannot be edited or deleted | No edit/delete actions |
| `CREDENTIAL_USERNAME_REQUIRED` | 400 | A `username_password` credential was saved without a username | Under **Username** |
| `CREDENTIAL_SECRET_REQUIRED` | 400 | The kind's secret is missing (guard; the validator answers first) | Under the secret |

## Audit

Category `credential`, target = the credential (id, name). Details name things, never a secret value.

| Action | When | Details |
|---|---|---|
| `credential.create` | Created on this page, from the server form ("Save as reusable credential"), or by the startup move (actor `System`) | `kind`, `source` (`library` \| `server_form` \| `migration`), `serverId` / `repositoryId` |
| `credential.update` | Edited on this page | `kind`, `changed` (`description`, `username`, `secret`) |
| `credential.delete` | Deleted on this page | `kind` |
| `credential.use` | Its secret is about to be sent on a user's test, **before** it leaves: repository *Test* / *Test connection*, server *Test connection* with a saved credential | `kind`, `purpose` (`repository_test` \| `server_test`), `destination` (normalized URL, or `host:port`), `repositoryId` |

Deploy runs that fetch a repository are traced by the run itself (`application_runs`), not as `credential.use`.
Private server credentials are traced through the server's events (`server.*`, `credentialDeleted`).

## Legacy repository tokens

Before the library, a Git repository stored its token itself. On startup (after migrations) the Api moves each such
token into a named `token` credential `<repository>-token` (`-2`, `-3`, … when the name is taken), re-encrypted for
purpose `credential`, and points the repository at it. Idempotent; logs counts only. A token that no longer decrypts
(key ring changed) is left in place with a warning: pick or create a credential for that repository.

**Text fields** (SEC-54): `name` and `description` (create, update) hold no control, invisible or text-direction character (`U+202E`, zero-width,
NUL; line breaks and tabs only in descriptions); else 400 `VALIDATION_FAILED` with the field.
