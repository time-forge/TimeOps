# Credentials Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** One workspace credential library (kinds `username_password`, `ssh_key`, `token`) picked by servers and Git
repositories; repository tokens moved into it.

**Spec:** `docs/superpowers/specs/2026-11-13-credentials-design.md`

## Global Constraints

- Rules: `backend.md`, `database.md`, `frontend.md`, `testing.md`; migrations for both providers; agents never commit.
- Secrets only through `ISecretProtector`; never in responses, logs, audit details.
- Existing server flows (inline password / key, TimeOps key, private credentials deleted with their server) keep working.

## Review Focus

1. A private (unnamed) credential never appears in the library or in a picker — test in Task 2.
2. Updating a credential with secret fields null keeps the secret — test in Task 2.
3. The one-time move is idempotent and keeps the token usable (Test connection still ok) — test in Task 3.
4. Deleting a credential used by a server or a repository is refused and names it — test in Task 2.
5. Workspace delete with credentials referenced by repositories works on Postgres — `WorkspaceDeleteTests` in Task 3.

---

### Task 1: Domain and migration
- `CredentialType`: `UsernamePassword` (stored `username_password`, SQL update from `password`), `SshKey`, `Token`;
  `Credential`: `Description`, `Username`, `Library(...)` factory for named credentials, `UpdateDetails(...)`.
- `SourceRepository`: `CredentialId`; legacy token columns kept (read by the move only).
- Migrations `CredentialLibrary` (both providers): new columns, FK + index `(workspace_id, credential_id)` on
  `source_repositories`, type rename. `docs/database.md`.

### Task 2: Credentials API
- Contracts, `ICredentialService` (list with used-by, get, create, update, delete), validators, `CredentialErrors`,
  mappings, audit actions; `ICredentialRepository`: `ListLibraryAsync(kind?)`, `ListUsagesAsync`; endpoints.
- Servers: `SavedCredentialServerAuth` in create / update / test connection (kind check).
- Tests: CRUD per kind, invalid SSH key, name taken, private credentials hidden, null keeps secret, TimeOps key read
  only, delete in use (server, repository), kind not supported for a server.

### Task 3: Repositories on credentials + one-time move
- `SourceRepositoryService` / contracts / validators: `credentialId`; fetch and test decrypt the credential (purpose
  `credential`); `AppRunExecutionService.FetchAsync` too.
- `CredentialMoveStep` (startup, after migrations): tokens → credentials, idempotent.
- Tests: create / test / update with a credential, kind not supported (`ssh_key` for a repository in step 1), move
  (a seeded legacy token becomes a credential, runs again harmlessly), Git app run with a credential, workspace delete.

### Task 4: Frontend
- `pnpm gen:api`; Credentials page + dialog per kind; server dialog "Saved credential"; repository dialog credential
  select + "New credential"; navigation entry.
- lint, typecheck, build, prettier.

### Task 5: Docs and review
- `docs/api/credentials.md`, servers / source-repositories API docs, user guide (`credentials.md`, repositories,
  n8n walkthrough), `AGENTS.md` decisions.
- `convention-reviewer`, independent reviewer, full suites (SQLite + Postgres when Docker runs).
