# Credentials (design, 2026-11-13)

One workspace library of credentials, Jenkins-style: each credential has a **kind**; every place that logs in somewhere
(servers, Git repositories, later registries, webhooks, cloud stores) **picks** one instead of storing its own secret.
Today two stores exist: `credentials` (servers: password / SSH key, the generated "TimeOps key") and the token columns
of `source_repositories`. This step extends `credentials` into the shared library and moves repositories onto it.

Prior art: Jenkins Credentials (kinds: username with password, secret text, SSH username with private key,
certificate), n8n Credentials (typed, generic Basic / Bearer / Header / OAuth2, picked by nodes), Azure DevOps service
connections (target + authentication scheme), Octopus Deploy accounts, Argo CD repo-creds. Workspace secrets
(`${{ secrets.X }}`) stay separate: they are values injected into deployments, not logins TimeOps uses (n8n
variables vs credentials, Azure DevOps variable groups vs service connections).

## Scope (step 1)

| In | Later |
|---|---|
| Kinds `username_password`, `ssh_key`, `token` | `github_app`, `http_header` / `bearer`, `oauth2_client`, cloud identities, certificates |
| Credentials page: list (kind, description, used by, last used), create / edit / delete, filter by kind | Permissions per role, sharing across workspaces |
| Servers: pick a saved credential, besides today's inline password / key / TimeOps key | |
| Source repositories: pick a credential (`token` or `username_password`) or none; "+ New credential" in the dialog | SSH (`ssh_key`) and GitHub App for Git (engine support needed) |
| Existing repository tokens moved into credentials once at startup | URL-prefix templates (Argo CD repo-creds) |

## Model

`credentials` (existing table, extended):

| Column | Notes |
|---|---|
| `type` | `username_password` (was `password`), `ssh_key`, `token` (new). The rename is an SQL update in the migration |
| `name` | null = **private**: entered inline for one consumer (a server), deleted with it, not listed in the library (today's behaviour). Named = in the library, picked anywhere; unique per workspace |
| `description` (new, 500) | |
| `username` (new, 200) | public: the login of `username_password`, the optional username of `token` (Git: empty = host default) and of `ssh_key`. Servers keep their own SSH username on the server |
| `secret_ciphertext` | `ISecretProtector`, purpose `credential` for every kind; JSON per kind (`password`; `privateKey` + `passphrase`; `token`). Never returned |
| `source`, `public_key`, `key_algorithm`, `key_fingerprint`, `last_used_at` | unchanged (the TimeOps key is the `generated` `ssh_key`) |

`source_repositories`: `credential_id` (new, `(workspace_id, credential_id)` FK, cascade for workspace deletion; the
service refuses to delete a credential in use) replaces `auth_type` / `username` / `token_ciphertext`. Null = public.
The old columns stay in this step (read only by the one-time move) and are dropped by a later migration.

**One-time move** (Api startup, after migrations, idempotent): every repository with a token and no credential gets a
named `token` credential `<repository name>-token` (suffix `-2`, `-3` when taken), username copied, token decrypted
with purpose `source-token` and encrypted with purpose `credential`; the repository points at it; its old columns are
cleared. Logged as counts, never values.

## Kinds per consumer

| Consumer | Kinds |
|---|---|
| Server (SSH) | `ssh_key`, `username_password` (+ TimeOps key, + inline private credential as today) |
| Git repository (HTTPS) | `token`, `username_password` |

A consumer offered a credential of another kind answers 400 `CREDENTIAL_KIND_NOT_SUPPORTED`.

## API

`/api/v1/workspaces/{ws}/credentials`:

| Method | Route | Notes |
|---|---|---|
| GET | `/` | named credentials (+ the TimeOps key; the UI filters by the kinds a consumer accepts); each with `usedBy [{ type: server \| source_repository, id, name }]` |
| GET | `/{id}` | one |
| POST | `/` | `{ name, kind, description?, username?, password? \| token? \| privateKey?, passphrase? }`; SSH keys are parsed (algorithm, fingerprint) as for servers |
| PUT | `/{id}` | same fields; secret fields **null keep** the stored secret; the kind never changes; the TimeOps key cannot be edited |
| DELETE | `/{id}` | 409 `CREDENTIAL_IN_USE` (names the consumers); the TimeOps key cannot be deleted |

Errors (`CREDENTIAL_*`): `NOT_FOUND`, `NAME_TAKEN`, `IN_USE`, `KIND_NOT_SUPPORTED`, `INVALID_KEY`, `WORKSPACE_KEY`
(read only). Audit: `credential.create` / `.update` / `.delete` (details: kind, `secretChanged`; never values).
Responses never carry secrets: `hasSecret`, `publicKey` / fingerprint for keys.

Servers: `ServerAuth` gains `SavedCredentialServerAuth { credentialId }` (create, update, test connection).
Repositories: `CreateSourceRepositoryRequest` / `UpdateSourceRepositoryRequest` / `TestSourceConnectionRequest` take
`credentialId?` instead of `authType` / `username` / `token`; the response returns `credentialId` and `credentialName`.

## UI

- **Credentials** page (sidebar Infrastructure): table (name, kind, description, used by, last used), kind filter, New
  credential dialog whose fields follow the kind, edit (secret empty = keep), delete (disabled while used, says by
  whom). The TimeOps key first, with its public key to copy.
- Server dialog: authentication adds **Saved credential** (select of `ssh_key` / `username_password`).
- Repository dialog: **Credential** select (None, or `token` / `username_password` credentials) + **New credential**
  opening the credential dialog preset to `token`; Test connection uses the chosen credential.

## Docs

`docs/database.md`, `docs/api/credentials.md` (new), `docs/api/servers.md`, `docs/api/source-repositories.md`, user
guide (`credentials.md`, repositories page, n8n walkthrough step 2), `AGENTS.md` decisions row.

## Left to the builder

Component split, exact copy, where the move runs (a hosted step after `DatabaseInitializer`).
