# Profile Templates and Workspace Profiles Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Templates API (list + detail), workspace profiles (CRUD + validate) in the DB, runs started from YAML with a
stored snapshot, and a Sheet with a CodeMirror YAML editor to pick, edit, add, save and run profiles.

**Architecture:** Built-in profiles become templates behind `IProfileTemplateSource`; workspace profiles are an
aggregate (`ProvisionProfile`) with a repository; `RunService` parses the request's YAML and stores it on the run; the
worker parses the snapshot (built-in catalog fallback for old runs). Frontend replaces `ProvisionDialog` with
`RunProfileSheet`.

**Tech Stack:** .NET 10, EF Core (SQLite + Postgres), FluentValidation, xunit v3; React, TanStack Query, shadcn Sheet,
`@uiw/react-codemirror` 4.25.12, `@codemirror/lang-yaml` 6.1.3, `@codemirror/lint` 6.9.7.

**Spec:** `docs/superpowers/specs/2026-11-10-profile-templates-design.md`

## Global Constraints

- No commits (AGENTS.md). Services never inject `AppDbContext`; repositories take `workspaceId`; errors from catalogs.
- YAML ≤ 64000 chars (`ProvisionProfile.YamlMaxLength`, `ProvisionRun.ProfileYamlMaxLength`, validator).
- YAML holds no secrets: parser rejects `default` on a `sensitive: true` input.
- Migrations for **both** providers (`dotnet ef migrations add AddProfiles --project Src/TimeOps.Migrations.Sqlite -- sqlite`
  and the Postgres equivalent); `docs/database.md` updated in the same change.
- Template API is global (`/api/v1/profile-templates`); workspace profiles under `/api/v1/workspaces/{ws}/profiles`.
- Error codes: `PROFILE_NOT_FOUND` 404, `PROFILE_NAME_TAKEN` 409, `PROFILE_INVALID` 400 (`details["yaml"]`, plus
  `line` in the message when known), `PROFILE_TEMPLATE_NOT_FOUND` 404.
- Backend `dotnet test --solution TimeOps.slnx` and frontend lint/typecheck/build/prettier green.

## Review Focus

1. **Editing YAML while a run is queued** must not change what that run executes (snapshot) → test in Task 4.
2. **A workspace profile of another workspace** by id on start/get/update/delete → 404 → test in Task 3/4.
3. **YAML that parses but renames `metadata.name` to an existing profile on update** → 409 → test in Task 3.
4. **Apply this plan for a plan run created before this change (no snapshot)** must still work (template by name) → Task 5 UI + Task 4 fallback test.
5. **Syntax error line** reaches the editor → test in Task 1 (line) and Task 3 (validate response).

---

### Task 1: Engine — template YAML text, syntax line, no sensitive defaults

**Files:** Modify `backend/Src/TimeOps.Provisioning/Profiles/ProfileCatalog.cs`, `ProfileParser.cs`, `Profile.cs`
(`ProfileFormatException.Line`); Test `backend/Tests/TimeOps.Provisioning.Tests/ProfileParserTests.cs`.

**Produces:** `ProfileCatalog.FindYaml(string name) → string?`; `ProfileFormatException(string message, Exception? inner = null, int? line = null)` with `int? Line`.

- [ ] Tests: `SyntaxError_CarriesLine` (YAML with a bad indent on line 5 → `Line == 5`); `SensitiveInputWithDefault_IsRejected`
  (message contains `spec.inputs.token.default`); `Catalog_FindYaml_ReturnsTheEmbeddedFile` (`FindYaml("hello")` contains `kind: Profile`).
- [ ] RED → implement (YamlDotNet `YamlException.Start.Line`) → GREEN; full suite green.

### Task 2: Template API

**Files:** Create `Application/Abstractions/IProfileTemplateSource.cs`, `Application/Features/Profiles/IProfileTemplateService.cs`,
`ProfileErrors.cs`, `ProfileMappings.cs`; `Contracts/Profiles/ProfileContracts.cs`; `Infra/Services/Profiles/BuiltInProfileTemplateSource.cs`,
`ProfileTemplateService.cs`; `Api/Endpoints/ProfileTemplateEndpoints.cs`. Remove `ProfileEndpoints` from `RunEndpoints.cs`,
`IProfileService`/`ProfileService` (old list) and `ProfileResponse` usage. Test `IntegrationTests/FeatureTests/ProfileTest/ProfileTemplateTests.cs`.

**Produces:**
- `IProfileTemplateSource { Task<IReadOnlyList<ProfileTemplate>> ListAsync(CancellationToken ct); Task<ProfileTemplate?> FindAsync(string name, CancellationToken ct); }`,
  `public sealed record ProfileTemplate(Profile Profile, string Yaml)` (registered singleton by hand).
- Contracts: `ProfileInputResponse` (existing shape), `ProfileSummaryResponse(string Name, string Description, IReadOnlyList<string> SupportedOs, IReadOnlyList<string> SupportedArch, int StepCount)`,
  `ProfileTemplateResponse(string Name, string Description, IReadOnlyList<string> SupportedOs, IReadOnlyList<string> SupportedArch, IReadOnlyList<ProfileInputResponse> Inputs, IReadOnlyList<string> Steps, string Yaml)`.
- `IProfileTemplateService.ListAsync(string? search, ct) → Result<IReadOnlyList<ProfileSummaryResponse>>` (case-insensitive on name/description, ordered by name);
  `GetAsync(string name, ct) → Result<ProfileTemplateResponse>`.
- Endpoints: `GET /profile-templates?search=` (`GetProfileTemplates`), `GET /profile-templates/{name}` (`GetProfileTemplate`).

- [ ] Tests: `List_ReturnsBuiltInsWithoutYaml` (contains `hello`, `k3s-uninstall`); `List_Search_Filters` (`search=k3s` → only k3s ones);
  `Get_ReturnsYamlAndInputs` (`hello` yaml contains `kind: Profile`, inputs has `message`); `Get_Unknown_404` (`PROFILE_TEMPLATE_NOT_FOUND`).
- [ ] RED → implement → GREEN; update `RunTests.Profiles_ListsBuiltIns` to the new endpoint; full suite green.

### Task 3: Workspace profiles (DB, CRUD, validate)

**Files:** Create `Domains/Entities/ProvisionProfile.cs`, `Domains/Repositories/IProfileRepository.cs`,
`Infra/Configurations/ProvisionProfileConfiguration.cs`, `Infra/Repos/ProfileRepository.cs`,
`Application/Features/Profiles/IProfileService.cs`, `Validators/ProfileYamlRequestValidator.cs`,
`Infra/Services/Profiles/ProfileService.cs`, `Api/Endpoints/ProfileEndpoints.cs`; migrations `AddProfiles` (both);
modify `ProvisionRun` (+ `ProfileYaml`, `ProfileId`, `SourceTemplate`, config). Test `FeatureTests/ProfileTest/ProfileTests.cs`.

**Produces:**
- `ProvisionProfile(Guid workspaceId, string name, string description, string yaml, string contentHash, string? sourceTemplate, DateTime now)`;
  `Update(name, description, yaml, contentHash, now)`; constants `NameMaxLength = 100`, `DescriptionMaxLength = 500`,
  `YamlMaxLength = 64000`, `ContentHashMaxLength = 32`, `SourceTemplateMaxLength = 100`.
- `IProfileRepository : IRepository<ProvisionProfile>`: `FindAsync(ws, id)`, `ListAsync(ws)`, `NameExistsAsync(ws, name, Guid? exceptId)`.
- Contracts: `CreateProfileRequest(string Yaml, string? SourceTemplate)`, `UpdateProfileRequest(string Yaml)`,
  `ValidateProfileRequest(string Yaml)`, `WorkspaceProfileResponse(Guid Id, string Name, string Description, IReadOnlyList<string> SupportedOs, IReadOnlyList<string> SupportedArch, int StepCount, string? SourceTemplate, DateTime CreatedAt, DateTime? UpdatedAt)`,
  `WorkspaceProfileDetailResponse(WorkspaceProfileResponse Profile, IReadOnlyList<ProfileInputResponse> Inputs, IReadOnlyList<string> Steps, string Yaml)`,
  `ProfileValidationResponse(bool Valid, string? Error, int? Line, string? Name, IReadOnlyList<ProfileInputResponse> Inputs, IReadOnlyList<string> Steps)`.
- `IProfileService`: `ListAsync(ws)`, `GetAsync(ws, id)`, `CreateAsync(ws, CreateProfileRequest)`, `UpdateAsync(ws, id, UpdateProfileRequest)`,
  `DeleteAsync(ws, id)`, `Validate(ValidateProfileRequest) → ProfileValidationResponse` (never an error result).
- Endpoints under `/workspaces/{ws}/profiles`: GET `/`, GET `/{profileId}`, POST `/`, PUT `/{profileId}`, DELETE `/{profileId}`, POST `/validate`.
- Indexes: `provision_profiles` unique `(workspace_id, name)`, alternate key `(workspace_id, id)`.

- [ ] Tests: `Create_FromTemplateYaml_ThenGet`; `Create_InvalidYaml_400WithDetails`; `Create_DuplicateName_409`;
  `Update_RenameToExistingName_409`; `Update_ChangesYamlAndName`; `Delete_ThenGet404`; `OtherWorkspace_404` (get/update/delete);
  `Validate_Ok_ReturnsInputs`; `Validate_SyntaxError_ReturnsLine`; `Validate_SensitiveDefault_Invalid`; `Create_TooLargeYaml_400`.
- [ ] RED → entity/config/repo/migrations (both; inspect: snake_case, bounded strings) → service/endpoints → GREEN; full suite.

### Task 4: Runs from YAML with snapshot

**Files:** Modify `Contracts/Runs/RunContracts.cs` (`StartRunRequest(string Yaml, IReadOnlyDictionary<string,string>? Inputs, bool CheckMode, Guid? ProfileId, string? Template)`,
`RunDetailResponse` + `string? ProfileYaml`), `StartRunRequestValidator` (Yaml required ≤ 64000), `RunService.StartAsync`,
`RunExecutionService` (parse snapshot; fallback `catalog.Find(run.Profile)` when null), `ProvisionRun` ctor (+ yaml, profileId, template),
`RunMappings`; tests `RunTests.cs`, `RunsHubTests.cs` (helpers send template YAML).

- [ ] Tests: `Start_FromInlineYaml_StoresSnapshot_AndRunsIt` (custom YAML with a `shell` step `echo custom-step` → log contains `ran: echo custom-step`,
  detail `profileYaml` equals the request); `Start_EditingProfileAfterQueue_DoesNotChangeTheRun` (start, update workspace profile, run executes original);
  `Start_InvalidYaml_400`; `Start_ProfileIdOfAnotherWorkspace_404`; `Start_UnknownTemplate_404`; `OldRunWithoutSnapshot_RunsFromCatalog`
  (insert a queued run with `ProfileYaml = null` via the repository, worker runs `hello`).
- [ ] RED → implement → GREEN; full suite.

### Task 5: Frontend Sheet + editor

**Files:** `pnpm add @uiw/react-codemirror@4.25.12 @codemirror/lang-yaml@6.1.3 @codemirror/lint@6.9.7`; run the Api and `pnpm gen:api`;
create `services/api/profile-service.ts`, `hooks/api/use-profile.ts`, `components/runs/run-profile-sheet.tsx`, `components/runs/yaml-editor.tsx`;
modify `services/api/run-service.ts`, `hooks/api/use-run.ts`, `@types/models/server.ts`, `routes/_app/servers/$serverId.tsx`
(open the Sheet), `routes/_app/runs/$runId.tsx` (View YAML, Apply this plan with snapshot); delete `components/runs/provision-dialog.tsx`.

- [ ] Sheet: left — search input, "Templates" (list API), "My profiles" (workspace list); right — `YamlEditor` (CodeMirror,
  lang-yaml, lint diagnostic from validate `line`/`error`, debounced 400 ms), note "Do not put secrets in YAML — use a sensitive input.",
  inputs form from the validation summary, buttons **Plan** (primary), **Apply now**, **Add to workspace** (template or edited YAML),
  **Save** (workspace profile, dirty), **Delete** (workspace profile, `ConfirmDialog` destructive). Run starts send `yaml`, `profileId`/`template`.
- [ ] Run page: "View YAML" (read-only editor in a Sheet) when `profileYaml`; "Apply this plan" sends the snapshot (old run without snapshot:
  fetch the template by `run.profile`); sensitive inputs → open the Sheet prefilled.
- [ ] `pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"`.

### Task 6: Docs and review

`docs/api/profiles.md` (new), `docs/api/runs.md`, `docs/database.md`, `docs/provisioning.md` (secrets rule, templates),
`docs/ui.md` (Sheet), `docs/roadmap.md` 5.9 (part B done), `AGENTS.md` docs list if needed; `convention-reviewer`; final review.
