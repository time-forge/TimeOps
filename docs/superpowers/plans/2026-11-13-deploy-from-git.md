# Deploy from Git Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Applications with source **Git** (connected repository + path + revision + value files): every run fetches the
commit, renders the chart or YAML directory, records the commit; "Run again" redeploys it.

**Architecture:** new columns on `applications` / `application_runs` (both providers); `AppRunExecutionService` gains a
"Fetch source" step using `ISourceFetcher`; `TimeOps.Kubernetes` renders a local chart path (no reference to Sources);
the cache worker learns which runs are active; form and pages in React.

**Spec:** `docs/superpowers/specs/2026-11-13-deploy-from-git-design.md`

## Global Constraints

- `.claude/rules/backend.md`, `database.md`, `kubernetes.md`, `sources.md`, `frontend.md`, `testing.md`; migrations for
  **both** providers; agents never commit.
- `TimeOps.Kubernetes` must not reference `TimeOps.Sources`: it only receives a directory path.
- Tokens: decrypted in memory for the fetch only; never in logs, run records, errors.

## Review Focus

1. The snapshot is deleted on success, failure **and** cancellation — test in Task 3.
2. Value file `../secrets.yaml` or an absolute path is refused before helm runs — test in Task 2.
3. "Run again" on a branch-based run deploys the old commit even after the branch moved — test in Task 3.
4. A repository used by an application cannot be deleted (409) — test in Task 4.
5. A Helm-repo application is unaffected (same steps, no Fetch source) — test in Task 3.

---

### Task 1: Model and migrations
- `AppSourceType.Git`; `App`: `SourceRepositoryId`, `SourcePath`, `SourceRevision`, `ValueFilesJson` (+ max lengths,
  validation in `ApplySettings`); `AppSnapshot` gains them; `AppRun` copies them and gains `CommitSha`, `CommitRef`,
  `CommitSubject` + `RecordCommit(...)`.
- EF: composite FK to `source_repositories` (cascade), index `(workspace_id, source_repository_id)` for the in-use check;
  migrations `AddGitSource` (SQLite + Postgres); `docs/database.md`.
- Tests: `WorkspaceDeleteTests` with a Git application.

### Task 2: Render a local chart / YAML directory
- `TimeOps.Kubernetes/Rendering`: `ChartSourceType.LocalChart`; `RenderRequest.ValueFiles`; `HelmTemplateRenderer` passes
  `-f` for each value file before the app values; `helm dependency build` when `Chart.yaml` has dependencies and
  `charts/` misses them.
- Infra `Apps/GitSourceLayout` (detect Helm / Kustomize / YAML dir; resolve value files inside the root; read YAML files).
- Tests (engine, fake helm): args order (`-f file… -f app-values`), dependency build call; layout tests on temp dirs
  (`../x.yaml` refused, missing file refused, Kustomize refused, empty dir refused, YAML files joined in name order).

### Task 3: Fetch source step in runs
- `AppRunSteps.FetchSource`; `AppRunExecutionService`: fetch (resolve → checkout → detect → record commit) before Render,
  `await using` the snapshot; errors mapped by `SourceErrorKind`.
- `AppRunService.StartAsync(fromRunId)`: Git runs pin `SourceRevision` to the old run's `CommitSha`.
- Integration tests (fixture repo over `file://`, factory already allows it): Git app plan → steps include Fetch source,
  run has commit; chart rendered from the fixture (FakeManifestRenderer records the local chart path); work dir gone after
  success / failure / cancel; run again pins the commit after a new commit on main; Helm-repo app unchanged; missing
  path → failed run with message; deleted repository → failed run.

### Task 4: API, repository in use, cache owner
- Contracts + validators + mappings for the new fields; `AppErrors` codes; `SourceRepositoryService.DeleteAsync` → 409
  `SOURCE_REPOSITORY_IN_USE` (new repo method `IAppRepository.ListUsingSourceRepositoryAsync`); `IAppRepository.IsRunActiveAsync`
  + `SourceCacheWorker` owner check.
- Tests: create / update Git app (unknown repository, bad path, value files for Helm source refused), delete repository in
  use, worker owner check.
- `docs/api/applications.md`, `docs/api/source-repositories.md` (409).

### Task 5: Frontend
- `pnpm gen:api`; form source **Git repository** (repository select, path, revision, value files), app page source
  summary, run page commit line; `sourceItems`.
- `pnpm lint && pnpm typecheck && pnpm build`, prettier.

### Task 6: Docs and review
- User guide `applications/git.md`, n8n walkthrough step 5, `docs/kubernetes.md`, `docs/application-delivery.md`.
- `convention-reviewer`, independent reviewer, full suites (SQLite + Postgres).
