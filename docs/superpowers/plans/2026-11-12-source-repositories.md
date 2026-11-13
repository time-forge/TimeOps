# Source repositories Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Workspaces can connect Git repositories (public or token), test them, and see them on a Repositories page.

**Architecture:** `SourceRepository` aggregate + repository + `ISourceRepositoryService` (Application) /
`SourceRepositoryService` (Infra) over `ISourceFetcher` / `ISourceCache` from `TimeOps.Sources`; minimal API
endpoints; hourly cache worker; React page with TanStack Query.

**Tech Stack:** .NET 10, EF Core (SQLite + Postgres migrations), FluentValidation, xunit v3; React, TanStack, shadcn (Base UI).

**Spec:** `docs/superpowers/specs/2026-11-12-source-repositories-design.md`

## Global Constraints

- Follow `.claude/rules/backend.md`, `database.md`, `testing.md`, `frontend.md`; migrations for **both** providers.
- The token only as `ISecretProtector` ciphertext (purpose `source-token`); never in responses, logs, audit details.
- Agents never commit.

## Review Focus

1. Updating with `token = null` keeps the token; switching to `none` clears it — test in Task 2.
2. Same repository under another spelling (`.git`, trailing slash, host case) → `URL_TAKEN` — test in Task 2.
3. A failing test connection returns 200 with `ok = false`, never 5xx, and no token in the message — test in Task 2.
4. Workspace delete with repositories works on Postgres (cascade) — extend `WorkspaceDeleteTests` in Task 1.
5. Deleting a repository removes its cache entry — test in Task 2.

---

### Task 1: Domain, EF, migrations

- Create `Domains/Entities/SourceRepository.cs` (+ `SourceAuthType`), `Domains/Repositories/ISourceRepositoryRepository.cs`
  (`FindAsync`, `ListAsync`, `NameExistsAsync`, `NormalizedUrlExistsAsync(ws, url, exceptId)`),
  `Infra/Repos/SourceRepositoryRepository.cs`, `Infra/Configurations/SourceRepositoryConfiguration.cs`
  (unique `(workspace_id, name)`, unique `(workspace_id, normalized_url)`, AK `(workspace_id, id)`, cascade from workspace).
- Migrations `AddSourceRepositories` in both migration projects; `docs/database.md`.
- Extend `WorkspaceDeleteTests` with a repository row. Run on SQLite and Postgres.

### Task 2: Application, Infra service, Api, worker

- `SecretPurposes.SourceToken`, `AuditActions.SourceRepository*`, Contracts `SourceRepositories/`, `ISourceRepositoryService`,
  `SourceRepositoryErrors`, validators, mappings; `SourceRepositoryService`; `SourceRepositoryEndpoints`;
  `Api/Configs/SourcesConfig.cs` (options + `GitSources` singletons); `Workers/SourceCacheWorker`; workspace delete →
  `RemoveScopeAsync`.
- Integration tests `FeatureTests/SourceRepositoryTest/` with a local fixture repository over `file://`
  (`Sources:AllowedSchemes` = `https`, `file` in the factory, per-factory `Sources:CacheDirectory`): CRUD, every error
  code, token kept / replaced / cleared, test connection ok / not found / failing returns 200, delete removes cache.
- `docs/api/source-repositories.md`.

### Task 3: Frontend

- `pnpm gen:api` (Api running), `services/api/source-repository-service.ts`, `hooks/api/use-source-repository.ts`,
  route `routes/_app/repositories/index.tsx`, `components/repositories/*` (dialog, test result), navigation entry.
- `pnpm lint && pnpm typecheck && pnpm build`.

### Task 4: Docs and review

- `docs/user-guide/repositories.md`, `docs/application-delivery.md` step 2 built, `docs/ui.md` navigation if it lists pages.
- `convention-reviewer`, full test suites (SQLite + Postgres).
