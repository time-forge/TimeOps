# Environments (level 1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Workspace environments (named, ordered, coloured, protected, with placement rules) that applications pick,
with rule enforcement, a protected-run confirmation and environment-aware secret group scopes.

**Architecture:** New aggregate `AppEnvironment` (+ child `EnvironmentRule`) in Domains, `IEnvironmentService` in
Application, `EnvironmentService` in Infra, `EnvironmentEndpoints` in Api. Applications store a nullable
`EnvironmentId`; `AppService` checks rules on save, `AppRunService` checks the confirmation on start, secret group
scopes match the application's environment. React page + form/list changes.

**Tech Stack:** .NET 10, EF Core (SQLite + Postgres), FluentValidation, FluentResults; React, TanStack Query, shadcn on
Base UI, react-hook-form + zod.

**Spec:** `docs/superpowers/specs/2026-11-13-environments-design.md`

## Global Constraints

- English for all repository content. Agents never commit: leave changes in the working tree (overrides "Commit" steps).
- Migrations for both providers, same name `AddEnvironments`; `docs/database.md` updated in the same change.
- Every string column has a max length constant: name 100, description 500, color 20, namespace pattern 63
  (`SecretGroupScope.NamespacePatternMaxLength`), mode 20.
- Limits: 50 environments per workspace (`AppEnvironment.MaxPerWorkspace`), 50 rules per environment (`MaxRules`).
- Colours: `muted | info | success | warning | danger` only (enum `EnvironmentColor`, snake/lower stored).
- `applications.environment_id`: single-column FK, `ON DELETE SET NULL`; the one documented exception to composite FKs.
- Errors from the catalog `EnvironmentErrors` (codes `ENVIRONMENT_NOT_FOUND`, `ENVIRONMENT_NAME_TAKEN`,
  `ENVIRONMENT_IN_USE`, `ENVIRONMENT_LIMIT`, `ENVIRONMENT_ORDER_INVALID`, `ENVIRONMENT_NOT_ALLOWED`,
  `ENVIRONMENT_CONFIRMATION_REQUIRED`); documented in `docs/api/environments.md`.
- Audit category `environment`, actions `environment.create|update|delete|reorder` (constants in `AuditActions`).
- Run tests: `cd backend && ~/.dotnet/dotnet test --solution TimeOps.slnx`; Postgres too when Docker runs.
- Frontend: `pnpm gen:api` against a temporary Api on port 5055 (never the user's :5000), then lint, typecheck,
  build, prettier.

## Review Focus

1. Workspace delete on Postgres with environments, rules, scopes and applications pointing at them
   (`WorkspaceDeleteTests` extended in Task 1; run on Postgres when possible).
2. An environment id of another workspace on an application or scope is "not found", even though the application FK is
   single-column (test in Task 3).
3. Deleting an environment leaves its applications running and unlabelled, and is refused while a scope names it
   (tests in Task 2).
4. The secret "save and apply" sequencer still starts runs for protected applications the user selected (test in Task 3).
5. Name uniqueness ignores case and surrounding spaces (`Dev ` vs `dev`) (test in Task 2).

---

### Task 1: Domain, EF model, migrations

**Files:**
- Create: `backend/Src/TimeOps.Domains/Entities/AppEnvironment.cs` (`AppEnvironment`, `EnvironmentRule`,
  `EnvironmentColor`, `EnvironmentRuleMode`)
- Create: `backend/Src/TimeOps.Domains/Repositories/IEnvironmentRepository.cs`, `backend/Src/TimeOps.Infra/Repos/EnvironmentRepository.cs`
- Create: `backend/Src/TimeOps.Infra/Configurations/EnvironmentConfiguration.cs` (both entities)
- Modify: `App.cs` (`EnvironmentId`, `SetEnvironment(Guid?)`), `AppConfiguration.cs` (FK set null, index),
  `SecretGroup.cs` (`SecretGroupScope.EnvironmentId`, `Matches`/`Allows`/`ScopesAllow` take `Guid? environmentId`;
  scope tuples become `(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)`), `SecretGroupConfiguration.cs`,
  `AuditEvent.cs` (`AuditCategory.Environment`, actions)
- Create: migrations `AddEnvironments` in both migration projects; Modify: `docs/database.md`
- Test: `Tests/TimeOps.IntegrationTests/FeatureTests/WorkspaceTest/WorkspaceDeleteTests.cs` (extended in Task 3 once
  the API exists)

**Interfaces:**
- Produces:
  - `AppEnvironment(Guid workspaceId, string name, string? description, EnvironmentColor color, bool isProtected, int sortOrder, IEnumerable<(Guid? ClusterId, string NamespacePattern, EnvironmentRuleMode Mode)> rules, string createdBy, DateTime now)`
  - `void Update(string name, string? description, EnvironmentColor color, bool isProtected, IEnumerable<(...)>? rules, string actor, DateTime now)` (rules null = keep)
  - `void MoveTo(int sortOrder)`; `static string Normalize(string name)` (trim + lower invariant)
  - `bool NameMatches(string typed)` (trim, ignore case) for the confirmation
  - `EnvironmentRule.Matches(Guid clusterId, string @namespace)`; `int Specificity` (no `*` → int.MaxValue, else pattern length minus wildcards)
  - `IEnvironmentRepository : IRepository<AppEnvironment>`: `FindAsync(ws, id)` (tracked, with rules), `ListAsync(ws)` (with rules, by sort order),
    `NameExistsAsync(ws, normalizedName, Guid? exceptId)`, `CountAsync(ws)`, `MaxSortOrderAsync(ws)` (−1 when none),
    `ListScopeGroupNamesAsync(ws, environmentId)` (secret groups whose scopes name it).
  - `App.EnvironmentId` (Guid?), `App.SetEnvironment(Guid? environmentId, DateTime now)`.
  - `SecretGroup.Allows(Guid clusterId, string @namespace, Guid? environmentId)`; `SecretResolution.Denied(groups, clusterId, @namespace, environmentId)`.

- [ ] **Step 1:** Write the entities with the constants of Global Constraints; reuse `NamespacePatterns.IsValid` for rule patterns; constructor and `Update` throw on an empty name, more than `MaxRules` rules or an invalid pattern.
- [ ] **Step 2:** EF configuration: snake case tables `environments`, `environment_rules`; `normalized_name` unique with `workspace_id`; enums `HasSnakeCaseConversion`; composite FKs per the spec; `applications.environment_id` → `environments.id` `OnDelete(SetNull)` single column; `secret_group_scopes.environment_id` composite FK cascade.
- [ ] **Step 3:** Update every caller of `Allows` / `ScopesAllow` / `Denied` to pass the application's (or run's) environment id (`AppService`, `AppRunExecutionService`, `SecretGroupService`). The run reads the application's current environment (a label, not snapshotted).
- [ ] **Step 4:** Add migrations (`PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH" DOTNET_ROOT=$HOME/.dotnet dotnet ef migrations add AddEnvironments --project Src/TimeOps.Migrations.<P> --startup-project Src/TimeOps.Migrations.<P> -- <sqlite|postgres>`); check both are equivalent and that no unrelated key is renamed.
- [ ] **Step 5:** Update `docs/database.md` (ERD, the two tables, the two new columns, indexes with the query each serves, the single-column FK exception).
- [ ] **Step 6:** Build and run the whole suite: `cd backend && ~/.dotnet/dotnet build TimeOps.slnx && ~/.dotnet/dotnet test --solution TimeOps.slnx`. Expected: all pass (no behaviour changed yet).

### Task 2: Environments API

**Files:**
- Create: `backend/Src/TimeOps.Contracts/Environments/EnvironmentContracts.cs`
- Create: `backend/Src/TimeOps.Application/Features/Environments/` (`IEnvironmentService.cs`, `EnvironmentErrors.cs`, `EnvironmentMappings.cs`, `EnvironmentAudit.cs`, `EnvironmentPlacement.cs`, `Validators/EnvironmentValidators.cs`)
- Create: `backend/Src/TimeOps.Infra/Services/Environments/EnvironmentService.cs`, `backend/Src/TimeOps.Api/Endpoints/EnvironmentEndpoints.cs`
- Create: `docs/api/environments.md`
- Test: `Tests/TimeOps.IntegrationTests/FeatureTests/EnvironmentTest/EnvironmentTests.cs`, `EnvironmentRequests.cs`

**Interfaces:**
- Consumes: Task 1 entities and repository.
- Produces:
  - Contracts per the spec: `EnvironmentColorContract` (`muted|info|success|warning|danger`), `EnvironmentRuleModeContract` (`default|only`), `EnvironmentRuleRequest(Guid? ClusterId, string NamespacePattern, EnvironmentRuleMode Mode)`, `CreateEnvironmentRequest`, `UpdateEnvironmentRequest`, `ReorderEnvironmentsRequest(IReadOnlyList<Guid> Ids)`, `EnvironmentResponse`, `EnvironmentRuleResponse`, `EnvironmentMatchResponse(Guid? DefaultEnvironmentId, IReadOnlyList<Guid> AllowedEnvironmentIds)`.
  - `IEnvironmentService`: `ListAsync`, `GetAsync`, `CreateAsync`, `UpdateAsync`, `ReorderAsync`, `DeleteAsync`, `MatchAsync(ws, Guid clusterId, string @namespace)`.
  - `EnvironmentPlacement.Match(IReadOnlyList<AppEnvironment> environments, Guid clusterId, string @namespace) → (Guid? DefaultId, IReadOnlyList<Guid> AllowedIds)` and `bool Allows(that result, Guid? environmentId)` (empty allowed = any; otherwise the id must be in it, null refused). Used by Task 3 too.
  - Endpoint routes as in the spec; `/order` and `/match` mapped before `/{id}`.

- [ ] **Step 1: Failing tests** in `EnvironmentTests` (`ClusterApiFactory`, own workspace per test):
  - `Create_ReturnsEnvironment_LastInOrder` (two creates → sortOrder 0, 1; color default `muted`).
  - `Create_NameTakenIgnoringCaseAndSpaces_ReturnsConflict` (`dev` then `" Dev "` → 409 `ENVIRONMENT_NAME_TAKEN`).
  - `Create_InvalidPattern_ReturnsValidationFailed`; `Create_UnknownCluster_ReturnsClusterNotFound`.
  - `Update_RulesNull_KeepsRules`; `Update_Rename_Allowed`.
  - `Reorder_SetsOrder`; `Reorder_MissingOrDuplicateId_ReturnsOrderInvalid`.
  - `Delete_WithApplications_UnlabelsThem` (application keeps running, `environmentId` null afterwards).
  - `Delete_NamedByScope_ReturnsInUse` (409 `ENVIRONMENT_IN_USE`, message names the group).
  - `Match_PrefersExactPatternThenOrder` (rules `*` default dev and `prd-apps` default prod → `prd-apps` gives prod, `x` gives dev); `Match_OnlyRules_ReturnAllowedSet`.
  - `Get_OtherWorkspace_ReturnsNotFound`; `Audit_CreateUpdateDeleteReorder_Recorded` (no secret-like content, actor = admin).
  - `Limit_51st_ReturnsLimit` (create 50 via the API in a loop, then 400 `ENVIRONMENT_LIMIT`).
- [ ] **Step 2:** Run `~/.dotnet/dotnet test --project Tests/TimeOps.IntegrationTests --filter-class "*EnvironmentTests"`; expected: fails (no endpoint).
- [ ] **Step 3:** Implement contracts, validators (name 1–100 after trim, description ≤ 500, ≤ 50 rules, pattern valid, cluster id not `Guid.Empty`), service (cluster existence via `IClusterRepository`, `applicationCount` and `violations` via new `IAppRepository.ListPlacementsAsync(ws)` returning `(Guid AppId, Guid ClusterId, string Namespace, Guid? EnvironmentId)` once per list call), mappings, audit (`EnvironmentAudit`, like `CredentialAudit`), endpoints.
- [ ] **Step 4:** Run the class again; expected: pass. Write `docs/api/environments.md` (routes, bodies, codes, audit).

### Task 3: Applications use environments

**Files:**
- Modify: `TimeOps.Contracts/Apps/AppContracts.cs`, `AppRunContracts.cs`; `TimeOps.Contracts/SecretGroups/SecretGroupContracts.cs`
- Modify: `AppMappings.cs`, app validators, `AppErrors` stays; new codes live in `EnvironmentErrors`
- Modify: `AppService.cs` (create/update/list/get), `AppRunService.cs` (start), `IAppRepository`/`AppRepository` (`AppFilter.EnvironmentId`), `SecretGroupService.cs` + mappings + validators, `SecretApplySequencer` (sets `ConfirmEnvironment`)
- Modify: `docs/api/applications.md`, `docs/api/secrets.md`
- Test: `FeatureTests/EnvironmentTest/AppEnvironmentTests.cs`; extend `WorkspaceDeleteTests` (an environment with a rule and a scope, an application in it)

**Interfaces:**
- Consumes: `EnvironmentPlacement` (Task 2), `IEnvironmentRepository`.
- Produces: `CreateAppRequest`/`UpdateAppRequest` `Guid? EnvironmentId` (last optional parameter); `AppResponse`/`AppSummaryResponse` `EnvironmentId, EnvironmentName, EnvironmentColor, EnvironmentProtected`; `AppListRequest.EnvironmentId`; `StartAppRunRequest(AppRunMode Mode, Guid? FromRunId = null, string? ConfirmEnvironment = null)`; `SecretGroupScopeRequest(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId = null)`, `SecretGroupScopeResponse` + `EnvironmentId, EnvironmentName`.

- [ ] **Step 1: Failing tests** in `AppEnvironmentTests`:
  - `Create_WithEnvironment_ReturnsItsNameAndColor`; `List_FilterByEnvironment`.
  - `Create_EnvironmentOfOtherWorkspace_ReturnsEnvironmentNotFound`.
  - `Create_OnlyRuleOtherEnvironment_ReturnsNotAllowed` and `..._NoEnvironment_ReturnsNotAllowed`; `Update_ChangeEnvironment_CheckedAgain`.
  - `Apply_Protected_WithoutConfirmation_Returns400` (`ENVIRONMENT_CONFIRMATION_REQUIRED`); `Apply_Protected_ConfirmIgnoringCase_Starts`; `Plan_Protected_NoConfirmationNeeded`.
  - `SaveAndApply_ProtectedApplicationSelected_RunStarts` (secret update with apply selected → run queued).
  - `Scope_WithEnvironment_DeniesOtherEnvironment` (group scoped to prod; app in dev attaching it → the existing scope-denied error).
- [ ] **Step 2:** Run `--filter-class "*AppEnvironmentTests"`; expected: fail.
- [ ] **Step 3:** Implement: environment lookup by `(ws, id)` (other workspace → `ENVIRONMENT_NOT_FOUND`), placement check with `EnvironmentPlacement.Allows`, `App.SetEnvironment`, list filter + index use, confirmation in `AppRunService.StartAsync` for `Apply`/`Uninstall` when the application's environment is protected, scopes carry environment end to end, sequencer passes the name.
- [ ] **Step 4:** Run the class, then the whole suite; expected: all pass. Update the API docs.

### Task 4: Frontend

**Files:**
- Modify: `frontend/src/@types/api.gen.ts` (generated), `@types/models/` (new `environment.ts`, index)
- Create: `services/api/environment-service.ts`, `hooks/api/use-environment.ts`, `lib/environment.ts` (limits, colour → `ToneBadge` tone, rule mode labels), `components/environments/environment-dialog.tsx`, `components/environments/environment-badge.tsx`, `routes/_app/environments/index.tsx`
- Modify: `config/navigation.ts` (Environments → `/environments`), applications list (column + filter in URL search), `components/apps/app-form.tsx` (select + `/match` pre-fill + allowed set), the apply / uninstall confirm on the application page (`confirmText` = environment name when protected, sent as `confirmEnvironment`), `components/secrets/secret-group-dialog.tsx` (environment per scope row), the secret edit "save and apply" list (protected unchecked by default, lock icon)

**Interfaces:**
- Consumes: Task 2–3 contracts via `pnpm gen:api`.
- Produces: `useGetEnvironmentList(ws)`, `useCreateEnvironment`, `useUpdateEnvironment`, `useReorderEnvironments`, `useDeleteEnvironment`, `useEnvironmentMatch(ws, clusterId?, namespace?)`; environment mutations invalidate environments and the applications list.

- [ ] **Step 1:** Generate types (temporary Api on :5055 with a scratch SQLite file, then stop it).
- [ ] **Step 2:** Build the page, dialog, badge and the four integrations above following `.claude/rules/frontend.md` (icons from the registry, theme tones, `ConfirmDialog` with `confirmText` for delete, `ListPage`/`DataListCard`).
- [ ] **Step 3:** `pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"`; expected: clean.

### Task 5: Docs and review

**Files:**
- Create: `docs/user-guide/environments.md`; Modify: `docs/user-guide/README.md`, `docs/ui.md` (route row, navigation without "soon" for Environments), `docs/roadmap.md` (status), `docs/application-delivery.md` (level 1 built), `AGENTS.md` decisions row if needed (≤ 200 lines).

- [ ] **Step 1:** Write the user guide (create environments, order, colours, protected confirmation, rules for "one cluster per environment" and "dev-apps / prd-apps", secret group scopes by environment, what delete does).
- [ ] **Step 2:** Run the `convention-reviewer` agent and one independent reviewer on the whole change; fix findings or record rulings.
- [ ] **Step 3:** Full suite on SQLite; Postgres when Docker runs (tell the user if it does not).
