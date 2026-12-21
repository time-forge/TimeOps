# Workspace Variables Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Applications reference non-secret workspace configuration as `${{ vars.NAME }}`, resolved from the same groups as secrets, readable, recorded per run, and rolled out when it changes.

**Architecture:** A new aggregate `WorkspaceVariable` (plain text) lives in the existing `SecretGroup`s. The `SecretPlaceholders` tokenizer learns a second prefix, and both kinds are substituted in one pass. The last-wins rule moves into one generic helper that both kinds call. Secret behaviour does not change.

**Tech Stack:** .NET 10, EF Core (SQLite + Postgres), FluentResults, FluentValidation, xUnit v3; React, TanStack Query, shadcn on Base UI, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-20-workspace-variables-design.md`

## Global Constraints

- Work in the main checkout on `main` (user's decision, 2026-12-20: the Docker work is committed, the tree was clean at `034cb4e`).
- **Never commit, merge, rebase or push.** Every task ends with a checkpoint: suite green, changes left uncommitted.
- Line numbers here are from `58d71df`: search by symbol.
- English only in the repository; no third-party product names. No magic strings: literals live in constants.
- Names: `^[A-Z][A-Z0-9_]{0,99}$`, normalized with `SecretNames.Normalize`. Value: 1 to 4000 UTF-8 bytes, stored as given. At most 100 variable names per application (`App.FitsSecretNames`).
- `${{ secrets.NAME }}`, `timeops.io/secrets-checksum` and `SecretPurposes.WorkspaceSecret` keep their exact behaviour. Existing secret tests stay green **unedited**, except where a task says a constructor gained a parameter.
- DB, code and API keep the name "secret group". UI labels and user-facing messages say "Variable group".
- Services never inject `AppDbContext`; repository methods take `workspaceId`; commands validate first; timestamps come from `TimeProvider`.
- Run tests from `backend/`. If `dotnet` is missing use `~/.dotnet/dotnet`. One project: `dotnet test --project Tests/<Project>`; one class: add `-- --filter-class "*<ClassName>"`.

## Review Focus

1. A plain manifest with `replicas: ${{ vars.REPLICAS }}`: the value is a string, so the cluster refuses it. The run fails with the API's message and nothing is half-applied; the user guide says to use a chart value. (Task 5)
2. A short value (`80`, `on`) inside a longer ConfigMap text: changing it must still roll the pods. (Task 2)
3. A reference in `metadata.name` or `metadata.namespace`: refused, never applied under a literal or unchecked name. (Tasks 1, 5)
4. A variable and a secret with the same name in the same group and the same string: each resolves to its own value. (Tasks 1, 5)
5. A variable deleted or its group re-scoped between save and run: the run fails before connecting and names the variable or group. (Tasks 5, 7)

## File Map

| Area | Create | Modify |
|---|---|---|
| Engine | | `TimeOps.Kubernetes/Secrets/{SecretPlaceholders,RolloutStamp,ValueMask}.cs`, `TimeOps.Docker/ComposeEnvFile.cs` |
| Domain | `Entities/WorkspaceVariable.cs`, `Entities/IGroupedValue.cs`, `Repositories/IWorkspaceVariableRepository.cs` | `App`, `AppRun`, `DockerApp`, `DockerAppRun`, `SecretApplyItem`, `WorkspaceSecret`, `Permissions`, `AuditEvent`, `IAppRepository`, `IDockerAppRepository` |
| Contracts | `Variables/VariableContracts.cs` | `AppContracts`, `DockerContracts`, `SecretGroupContracts` |
| Application | `Features/Secrets/GroupResolution.cs`, `Features/Variables/{IVariableService,VariableErrors,VariableMappings,VariableResolution,VariableValues,VariableReferences}.cs`, `Features/Variables/Validators/VariableValidators.cs`, `Services/IVariableResolutionService.cs` | `SecretResolution`, app and Docker validators, errors, mappings, `DockerSecrets`, `ISecretApplySequencer` |
| Infra | `Configurations/WorkspaceVariableConfiguration.cs`, `Repos/WorkspaceVariableRepository.cs`, `Services/Variables/{VariableService,VariableResolutionService}.cs` | `AppService`, `AppRunService`, `AppRunExecutionService`, `SecretGroupService`, Docker app / run / execution services, configurations |
| Api | `Endpoints/VariableEndpoints.cs` | |
| Frontend | `routes/_app/variables/index.tsx`, `components/variables/{create,edit}-variable-dialog.tsx`, `components/apps/variable-picker.tsx`, `components/runs/used-variables.tsx`, `lib/variable-name.ts`, `services/api/variable-service.ts`, `hooks/api/use-variable.ts`, `@types/models/variable.ts` | navigation, permissions, editors, run pages, labels |

---

### Task 1: Engine — `${{ vars.NAME }}` in the tokenizer

**Files:**
- Modify: `backend/Src/TimeOps.Kubernetes/Secrets/SecretPlaceholders.cs`
- Test: `backend/Tests/TimeOps.Kubernetes.Tests/VariablePlaceholdersTests.cs` (new)

**Interfaces (produces):**

```csharp
// Names = secrets only, as today. The extra two-value Deconstruct keeps today's call sites compiling.
public sealed record PlaceholderScan(IReadOnlySet<string> Names, IReadOnlySet<string> Variables, IReadOnlyList<PlaceholderIssue> Issues)
{ public void Deconstruct(out IReadOnlySet<string> names, out IReadOnlyList<PlaceholderIssue> issues); }
public sealed record RenderedScan(IReadOnlySet<string> Names, IReadOnlySet<string> Variables,
    IReadOnlyList<PlaceholderIssue> Misplaced, IReadOnlyList<PlaceholderIssue> MisplacedVariables)
{ public void Deconstruct(out IReadOnlySet<string> names, out IReadOnlyList<PlaceholderIssue> misplaced); }

public const string VariablePrefix = "vars.";
public static string VariableReference(string name);                       // "${{ vars.NAME }}"
public static PlaceholderScan ScanValues(string valuesYaml);
public static PlaceholderScan ScanManifests(IReadOnlyList<Manifest> manifests);
public static RenderedScan ScanRendered(IReadOnlyList<Manifest> manifests);
public static string SubstituteValues(string valuesYaml, IReadOnlyDictionary<string, string> values, bool keepEscaped = false,
    IReadOnlyDictionary<string, string>? variables = null);
public static IReadOnlyList<Manifest> SubstituteManifests(IReadOnlyList<Manifest> manifests, IReadOnlyDictionary<string, string> values,
    IReadOnlyDictionary<string, string>? variables = null);
```

Rules:
- A token carries its kind. Secret placement is unchanged. A variable is allowed in any string value except a key and the identity paths `apiVersion`, `kind`, `metadata.name`, `metadata.namespace`.
- Save: a variable in a key gives `KeyMessage`-style text for variables; on an identity path: `"A variable cannot be used in apiVersion, kind, metadata.name or metadata.namespace."` Rendered: both go to `MisplacedVariables`.
- A substituted variable is never tokenized again. A resolved name missing from `variables` throws `SecretPlaceholderException("Variable X is not available.")`.
- Outside a Secret, a string holding a secret reference stays as written (today's rule). A string with a variable and a malformed reference gets the variable replaced and the malformed part kept.
- Malformed `${{ var.db-host }}` / `${{ vars.db-host }}` suggest `${{ vars.DB_HOST }}`, never a secret. A malformed variable outside a Secret reports this suggestion, not `PlacementMessage`.

- [ ] **Step 1: Write the failing tests** (helpers `Parse(yaml)` = `ManifestParser.Parse`; `Vars` = `API_URL` → `https://api.example.com`, `SAME` → `from-var`; `Secrets` = `SAME` → `from-secret`)

```csharp
[Fact] ScanValues_SeparatesKinds
    var scan = SecretPlaceholders.ScanValues("a: ${{ vars.API_URL }}\nb: ${{ secrets.DB }}");
    Assert.Equal(["API_URL"], scan.Variables); Assert.Equal(["DB"], scan.Names); Assert.Empty(scan.Issues);
[Theory] ScanManifests_VariableAnywhereInAValue_IsAllowed   // ConfigMap data, env[].value, annotation, Secret stringData
    Assert.Equal(["API_URL"], scan.Variables); Assert.Empty(scan.Issues);
[Theory] ScanManifests_VariableInKeyOrIdentity_IsRefused     // data key, apiVersion, kind, metadata.name, metadata.namespace
    Assert.Single(scan.Issues);
[Theory] ScanRendered_VariableInKeyOrIdentity_IsMisplaced
    Assert.Single(scan.MisplacedVariables); Assert.Empty(scan.Misplaced);
[Fact] ScanManifests_SecretInConfigMap_StillRefused          // next to a variable in the same string
    Assert.Single(scan.Issues);
[Fact] Substitute_SameNameInBothKinds_EachGetsItsOwn         // Secret stringData "${{ vars.SAME }}/${{ secrets.SAME }}"
    Assert.Equal("from-var/from-secret", value);
[Fact] Substitute_VariableHoldingASecretReference_StaysText   // variable value = "${{ secrets.SAME }}"
    // through SubstituteValues(keepEscaped: true) then SubstituteManifests on a ConfigMap and on a Secret:
    Assert.Equal("${{ secrets.SAME }}", value); Assert.DoesNotContain("from-secret", allText);
[Theory] Substitute_HostileValue_StaysOneScalar              // "a: \"b\" # c\n d", "{{ .Values.x }}", "$HOME `id`", "- x"
    Assert.Equal(value, parsedBackScalar); Assert.Equal(1, parsedMapping.Children.Count);
[Fact] SubstituteManifests_Base64SecretData_VariableReplacedAndReEncoded
[Fact] SubstituteManifests_VariableNextToMalformed_KeepsMalformed // "${{ vars.API_URL }} ${{ github.sha }}"
    Assert.Equal("https://api.example.com ${{ github.sha }}", value);
[Theory] Malformed_Suggests("${{ vars.api-url }}" | "${{ var.API_URL }}")
    Assert.Contains("${{ vars.API_URL }}", issue.Message);
[Fact] Escape_KeepsLiteral                                    // "$${{ vars.API_URL }}" → "${{ vars.API_URL }}", no name
```

- [ ] **Step 2:** `dotnet test --project Tests/TimeOps.Kubernetes.Tests -- --filter-class "*VariablePlaceholdersTests"`. Expected: build fails (`Variables` unknown).
- [ ] **Step 3:** Implement the interfaces and rules above.
- [ ] **Step 4:** Run the whole `TimeOps.Kubernetes.Tests` project. Expected: PASS, `SecretPlaceholdersTests` unedited.
- [ ] **Step 5:** Break it on purpose: let the variable branch fall back to `values`; `Substitute_SameNameInBothKinds_EachGetsItsOwn` must fail. Restore. Checkpoint.

### Task 2: Engine — roll pods when a variable changes

**Files:**
- Modify: `backend/Src/TimeOps.Kubernetes/Secrets/RolloutStamp.cs`, `ValueMask.cs`
- Test: `backend/Tests/TimeOps.Kubernetes.Tests/VariableRolloutTests.cs` (new), `SecretPreserverTests.cs` (add one)

**Interfaces (produces):**

```csharp
// RolloutStamp
public const string VariablesChecksumAnnotation = "timeops.io/variables-checksum";
public static IReadOnlyList<Manifest> ApplyVariables(IReadOnlyList<Manifest> manifests, IReadOnlyCollection<string> variableValues, string defaultNamespace);
// ValueMask
public static bool HoldsWord(string text, IEnumerable<string> values); // Holds, or a value < MinLength with no letter or digit on either side
```

Keys that count: in a core Secret, those where `Holds` is true; in a core ConfigMap's `data`, those where `HoldsWord` is true. Read paths: the Secret ones `References` already knows, plus `env[].valueFrom.configMapKeyRef`, `envFrom[].configMapRef`, `volumes[].configMap.name`, `volumes[].projected.sources[].configMap.name`. The hash input includes the object's kind, so a Secret and a ConfigMap with the same name differ.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory] ConfigMapRead_ChangesChecksum(envFrom | configMapKeyRef | volume | projected)
    // value https://a.example.com → https://b.example.com: both stamped, different; same value twice: equal
[Theory] EveryWorkloadKind_IsStamped(Deployment | StatefulSet | DaemonSet | CronJob); [Fact] Job_Untouched
[Fact] ShortValueInsideText_IsStamped        // data.app.conf "listen 80;" with variable "80"
[Fact] ShortValueInsideAWord_IsNot           // "port8080x" with variable "80"
[Fact] KeyRefToAnotherKey_IsNotStamped; [Fact] ConfigMapInOtherNamespace_IsNotStamped
[Fact] SecretChartRandomKey_DoesNotChangeChecksum
[Fact] SecretsChecksum_Unchanged_ByVariables // Apply(...) alone vs Apply then ApplyVariables: same secrets-checksum
[Fact] NoVariables_ReturnsInputUnchanged     // Assert.Same(manifests, result)
// SecretPreserverTests
[Fact] ChangedVariableInSecret_ReplacesTheLiveValue // storeValues holds the variable value; kept is empty
```

- [ ] **Step 2:** Run both classes. Expected: build fails. (`ChangedVariableInSecret…` passes already: it pins the rule Task 5 relies on.)
- [ ] **Step 3:** Implement. Share the stamping code between `Apply` and `ApplyVariables`; the string hashed for `secrets-checksum` must stay exactly as it is.
- [ ] **Step 4:** Run the whole project. Expected: PASS, `SecretDeliveryTests` unedited. Checkpoint.

### Task 3: Domain, tables and migrations

**Files:**
- Create / modify: the Domain and Infra configuration and repository files of the File Map
- Create: migration `AddWorkspaceVariables` in both migration projects
- Modify: `docs/database.md`
- Test: `backend/Tests/TimeOps.UnitTests/Features/Variables/WorkspaceVariableGuardTests.cs`, `backend/Tests/TimeOps.IntegrationTests/FeatureTests/VariableTest/WorkspaceVariableRepositoryTests.cs`

**Interfaces (produces):**

```csharp
public interface IGroupedValue { Guid GroupId { get; } string Name { get; } }            // WorkspaceSecret and WorkspaceVariable
public sealed class WorkspaceVariable : AggregateRoot, IGroupedValue {
    public const int NameMaxLength = 100, DescriptionMaxLength = 500, ValueMaxBytes = 4000;
    public WorkspaceVariable(Guid workspaceId, Guid groupId, string name, string? description, string value, string createdBy, DateTime now);
    public Guid WorkspaceId; public string? Description; public string Value;
    public static bool IsStorable(string? value);  // 1..4000 UTF-8 bytes, no unpaired surrogate, no control char but \t and \n
    public void SetValue(string value, string actor, DateTime now); public void SetDescription(string? description, string actor, DateTime now);
}
public interface IWorkspaceVariableRepository : IRepository<WorkspaceVariable> {
    // FindAsync, FindByNameAsync, ListAsync, ListInGroupsAsync, ListByGroupsAsync, CountByGroupAsync:
    // same parameters and tracking rules as IWorkspaceSecretRepository
}
// App and DockerApp
public string VariableRefsJson; public IReadOnlyList<string> VariableRefs(); public void SetVariableRefs(IReadOnlyList<string> names);
// App only; VariableRefs() is the union of both columns, as SecretRefs() is
public string RenderedVariableRefsJson; public void RecordRenderedVariableRefs(IReadOnlyList<string> names);
// AppRun and DockerAppRun
public const int VariableValuesJsonMaxLength = 3_000_000;   // 100 names x 4000 chars, worst JSON escaping
public string? VariableValuesJson; public void RecordVariables(string valuesJson);
// SecretApplyItem: SecretId becomes Guid?, new Guid? VariableId; today's constructor stays
public static SecretApplyItem ForVariable(Guid workspaceId, Guid variableId, Guid appId, Guid clusterId, Guid fromRunId, int order, string createdBy, DateTime now);
// IAppRepository, IDockerAppRepository
Task<IReadOnlyList<App /* DockerApp */>> ListUsingVariableAsync(Guid workspaceId, string name, CancellationToken ct);
// IDockerAppRepository: newest succeeded Apply run
Task<DockerAppRun?> FindLastSuccessfulApplyAsync(Guid workspaceId, Guid appId, CancellationToken ct);
// Permissions.Variables.Edit = "variables.edit", in All after Secrets.Edit
// AuditActions.VariableCreate/Update/Delete = "variable.create" / "variable.update" / "variable.delete"
```

Schema: `workspace_variables` mirrors `WorkspaceSecretConfiguration` (alternate key, both FKs, unique `(workspace_id, group_id, name)`, index `(workspace_id, name)`). `variable_refs_json` on `applications` and `docker_applications` and `rendered_variable_refs_json` on `applications`: max 4000, default `[]`. `variable_values_json` on `application_runs` and `docker_application_runs`: nullable. `secret_apply_items`: `secret_id` nullable, `variable_id` nullable with a cascading FK, check constraint `ck_secret_apply_items_one_source` (exactly one is set).

- [ ] **Step 1: Write the failing tests**

```csharp
// WorkspaceVariableGuardTests
[Theory] IsStorable: "x" true; "a\tb\nc" true; 4000 x 'a' true; "" false; 4001 x 'a' false; 1001 x "😀" false; "a\rb" false; "a\0b" false; "\ud800" false
[Fact] New_EmptyWorkspaceOrGroup_Throws; [Fact] SetValue_Unstorable_Throws_KeepsOldValue
[Fact] RunRecordsVariables_WorstCase_Fits     // 100 names, each 4000 x '"', serialized ≤ VariableValuesJsonMaxLength
// WorkspaceVariableRepositoryTests
[Fact] SameNameInTwoGroups_Allowed_InOneGroup_Refused   // DbUpdateException
[Fact] VariableAndSecret_SameNameSameGroup_Allowed
[Fact] OtherWorkspace_NotFound
[Fact] ListUsingVariable_MatchesWholeName               // an app using API_URL_V2 is not listed for API_URL
[Fact] ApplyItem_BothOrNeitherSource_Refused            // raw SQL insert violates the check constraint
[Fact] DeletingVariable_RemovesItsApplyItems; [Fact] DeletingWorkspace_RemovesVariables
```

- [ ] **Step 2:** Run both classes. Expected: build fails.
- [ ] **Step 3:** Implement entities, configurations and repositories.
- [ ] **Step 4:** From `backend/`, for `<P>` = `Sqlite` (`sqlite`) and `Postgres` (`postgres`):
  `PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH" DOTNET_ROOT=$HOME/.dotnet dotnet ef migrations add AddWorkspaceVariables --project Src/TimeOps.Migrations.<P> --startup-project Src/TimeOps.Migrations.<P> -- <sqlite|postgres>`.
  Read both: only the schema above, and no `DropTable` on `secret_apply_items` in the Postgres one.
- [ ] **Step 5:** Run both classes, then again with `TIMEOPS_TEST_DB_PROVIDER=postgres`. Expected: PASS on both.
- [ ] **Step 6:** Update the ERD in `docs/database.md`. Checkpoint.

### Task 4: Variables API (create, list, update, delete)

**Files:**
- Create: the Contracts, Application, Infra service and Api files of the File Map
- Modify: `SecretResolution.cs`, `SecretGroupService.cs`, `SecretGroupErrors.cs`, `SecretGroupContracts.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/VariableTest/VariableTests.cs`, `backend/Tests/TimeOps.UnitTests/Features/Variables/VariableResolutionTests.cs`

**Interfaces:**
- Consumes: Task 3.
- Produces:

```csharp
// Application: the only copy of last-wins; SecretResolution.Resolve delegates to it, its signature unchanged
public static class GroupResolution {
    public static (IReadOnlyDictionary<string, T> Found, IReadOnlyList<string> Missing) Resolve<T>(IReadOnlyList<Guid> groupOrder,
        IReadOnlyCollection<string> names, IEnumerable<T> candidates) where T : IGroupedValue; }
public sealed record AppliedVariable(Guid GroupId, string Value);                 // JSON fields "group", "value"
public sealed record ResolvedVariables(IReadOnlyDictionary<string, WorkspaceVariable> Found, IReadOnlyList<string> Missing)
{ public IReadOnlyDictionary<string, AppliedVariable> AppliedAll(); public IReadOnlyDictionary<string, string> Values(); }
public static class VariableValues { // run column; null or "" reads as empty
    public static IReadOnlyDictionary<string, AppliedVariable> Read(string? json); public static string Write(IReadOnlyDictionary<string, AppliedVariable> applied); }
public interface IVariableResolutionService {
    Task<ResolvedVariables> ResolveAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, IReadOnlyCollection<string> names, CancellationToken ct); }
public interface IVariableService { ListAsync; CreateAsync; UpdateAsync; DeleteAsync; } // parameters as ISecretService

// Contracts
public sealed record CreateVariableRequest(string Name, string Value, string? Description, Guid? GroupId = null);
public sealed record UpdateVariableRequest(string? Value, string? Description);   // null value keeps it
public enum VariableUsageRuntime { Cluster, Docker }
public sealed record VariableUsageResponse(Guid AppId, string AppName, VariableUsageRuntime Runtime, string? Location, string? AppliedValue, AppEnvironmentResponse? Environment = null);
public sealed record WorkspaceVariableResponse(Guid Id, string Name, string? Description, string Value, DateTime CreatedAt, string CreatedBy,
    DateTime? UpdatedAt, string? UpdatedBy, IReadOnlyList<VariableUsageResponse> UsedBy, Guid GroupId, string GroupName);
// SecretGroupResponse: int VariableCount after SecretCount. SecretGroupErrors.NotEmpty(string name, int secrets, int variables)
```

`VariableEndpoints`: group `/variables`, `/{variableId:guid}`; operations `GetVariables`, `CreateVariable`, `UpdateVariable`, `DeleteVariable`; writes need `Permissions.Variables.Edit`. Errors: `VARIABLE_NOT_FOUND` (404), `VARIABLE_NAME_TAKEN` (409), `VARIABLE_IN_USE` (409), else `VALIDATION_FAILED`, `SECRET_GROUP_NOT_FOUND`. Message for `${{` in a value: `"A variable cannot contain ${{. To combine it with a secret, write both references in a Secret's stringData."`. `Location` is the cluster or Docker host name. `AppliedValue` comes from the last successful apply when it used this group, else null. "Uses" follows `SecretService.ResolvingAppsAsync`: current groups, or the last successful apply's groups. Audit: category `WorkspaceSecret`, details `group`, and on update `value_changed`; never the value.

- [ ] **Step 1: Write the failing tests** (helper `VariableRequests` mirrors `SecretRequests`; applications are seeded with `SetVariableRefs`)

```csharp
// VariableResolutionTests
[Fact] Resolve_LastGroupWins; [Fact] Resolve_IgnoresGroupsNotAttached; [Fact] Resolve_MissingSortedDistinct
[Fact] Values_RoundTrip_QuotesNewlinesUnicode; [Fact] Values_ReadNull_IsEmpty
// VariableTests
[Fact] Create_NormalizesName_ReturnsValue            // "api-url" → "API_URL", value returned byte for byte, group "default"
[Theory] Create_BadValue_400("" | 4001 bytes | "a\rb" | "x ${{ secrets.DB }}" | "${{ vars.X }}")
[Fact] Create_SameNameSameGroup_409; OtherGroup_Ok; SameNameAsSecret_Ok
[Fact] Update_NullValue_KeepsValue_ClearsDescription
[Fact] Delete_InUse_409_NamesKubernetesAndDockerApps; Delete_ShadowedByLaterGroup_204
[Fact] DeleteGroup_HoldingOnlyAVariable_409_NotEmpty; GroupList_CountsVariables
[Fact] OtherWorkspacesVariable_404                    // PUT and DELETE
[Fact] Member_ReadsValues_NeedsVariablesEditToWrite  // GET 200; POST, PUT, DELETE 403 naming variables.edit; secrets.edit is not enough
[Fact] Audit_RecordsNameAndChange_NeverTheValue
[Fact] List_NeverContainsASecretValue
```

- [ ] **Step 2:** Run both classes. Expected: build fails.
- [ ] **Step 3:** Implement. `SecretGroupService` adds the variable count to its responses and its delete check.
- [ ] **Step 4:** Run both classes plus `*SecretGroupTests`, `*SecretTests`, `*RolePermissionTests`, `*EndpointAccessTests`. Expected: PASS. Checkpoint.

### Task 5: Kubernetes applications use variables

**Files:**
- Create: `backend/Src/TimeOps.Application/Features/Variables/VariableReferences.cs`
- Modify: `AppValidators.cs`, `AppErrors.cs`, `AppMappings.cs`, `AppContracts.cs`, `AppService.cs`, `AppRunService.cs`, `AppRunExecutionService.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/AppTest/AppRunVariableTests.cs`, `backend/Tests/TimeOps.UnitTests/Features/Variables/VariableReferencesTests.cs`

**Interfaces:**
- Consumes: Tasks 1 to 4.
- Produces:

```csharp
public static class VariableReferences {
    public static IReadOnlyList<string> Collect(AppSourceType sourceType, string? yaml, string? valuesYaml);
    public static bool Changed(IReadOnlyList<string> refs, bool applied, string? appliedJson, IReadOnlyDictionary<string, AppliedVariable> current); }
public sealed record AppliedVariableResponse(string Name, string GroupName, string Value);   // Contracts/Variables
// AppResponse: + IReadOnlyList<string> VariableRefs, bool VariablesChanged
// AppRunDetailResponse: + IReadOnlyList<AppliedVariableResponse> Variables (by name)
// AppErrors.VariableUnknown(...) = APP_VARIABLE_UNKNOWN, same shape as SecretUnknown, suggestions from AppSecretReferences.Suggest
```

Run order in `AppRunExecutionService`:
1. Collect both kinds. When either is non-empty, check groups and scopes once (extract this check from `ResolveNamesAsync`), then resolve both, before connecting.
2. `SubstituteValues(..., keepEscaped: true, variables)`.
3. `ScanRendered`: `MisplacedVariables` fails the run listing the paths, as `Misplaced` does; names found only in the render are resolved with the same checks and the 100-name limit.
4. `SubstituteManifests(..., variables)`, then `RolloutStamp.Apply`, then `RolloutStamp.ApplyVariables`.
5. `ApplyOptions.StoreValues` = secret values plus variable values.
6. Record `VariableValues.Write(...)` on the run, and the rendered names on the application after a successful apply.

`ValueMask`, `LeakScanner` and `RenderRequest.SensitiveValues` still get secret values only. The log line lists names and groups: `Workspace variables: API_URL from production`.

- [ ] **Step 1: Write the failing tests** (pattern: `AppRunSecretTests`)

```csharp
// VariableReferencesTests
[Fact] Changed: never applied → false; same value and group → false; other value → true; other group with the same value → true; new ref → true; removed ref → true
// AppRunVariableTests
[Fact] Apply_ConfigMapEnvAnnotation_GetTheValue_RunRecordsIt   // detail.Variables == [(API_URL, default, value)]
[Fact] Run_HelmValues_RendererGetsValue_NotAsSensitive
[Fact] Run_ReferenceOnlyInChartTemplate_Resolved_ThenInUse     // deleting the variable answers 409 afterwards
[Fact] ValueChange_SetsVariablesChanged_SameValueDoesNot
[Fact] ValueChange_Apply_ChangesChecksum_ReapplyDoesNot
[Fact] ValueChange_InsideExistingSecret_Lands                  // stringData "http://${{ vars.HOST }}"
[Fact] Save_UnknownName_400_SuggestsClosest; Save_NameHeldOnlyByASecret_IsUnknown
[Fact] Save_ReferenceInNamespace_400; Run_RenderedReferenceInName_Fails_NothingApplied
[Fact] Run_VariableDeletedSinceSave_FailsBeforeConnecting_NamesIt
[Fact] Run_GroupScopedAwaySinceSave_FailsBeforeConnecting      // the application references variables only
[Fact] Run_SecretReferenceForcedIntoVariable_StaysText        // value written through the repository; secret value absent from objects, run detail and log
[Fact] Run_SameNameSecretAndVariable_EachItsOwn
[Fact] Run_StringInNumericField_FailsWithTheClusterMessage     // fake API answers 400 for replicas: "3"
[Fact] Run_SecretsChecksum_SameWithAndWithoutVariables
```

- [ ] **Step 2:** Run both classes. Expected: build fails.
- [ ] **Step 3:** Implement validators (issues, 100-name limit for variables on its own), `AppService` save and response, execution, run detail.
- [ ] **Step 4:** Run both classes plus `*AppRunSecretTests`, `*AppSecretReferenceTests`, `*AppTests`. Expected: PASS.
- [ ] **Step 5:** Break it on purpose: pass secret values as `variables`; `Save_NameHeldOnlyByASecret_IsUnknown` or `Run_SameNameSecretAndVariable_EachItsOwn` must fail. Restore. Checkpoint.

### Task 6: "Save and apply" for a variable

**Files:**
- Modify: `IVariableService.cs`, `VariableService.cs`, `VariableEndpoints.cs`, `VariableContracts.cs`, `VariableValidators.cs`, `ISecretApplySequencer.cs` (reason text), log texts of `SecretApplySequencer.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/VariableTest/VariableApplyTests.cs`

**Interfaces:**
- Consumes: `SecretApplyItem.ForVariable`, `IWorkspaceSecretRepository.AddApplyItem` / `FindApplyItemAsync` (the one queue), `ISecretApplySequencer.AdvanceAsync`.
- Produces: `POST /variables/{variableId}/apply`, operation `ApplyVariable`, permissions `variables.edit` and `apps.deploy`, body `ApplyVariableRequest(IReadOnlyList<Guid> AppIds)` (1 to 100), answer `IReadOnlyList<SecretApplyResultResponse>`. `SecretApplyReasons.VariableNotUsing = "The application does not use this variable."`

Kubernetes applications only. A Docker application id is skipped with `SecretApplyReasons.AppNotFound`.

- [ ] **Step 1: Write the failing tests** (pattern: `SecretApplyTests`)

```csharp
[Fact] Apply_RerunsLastApply_WithTheNewValue
[Fact] Apply_SecretAndVariableItems_SameCluster_RunOneAfterTheOther
[Fact] Apply_NotUsing_NeverApplied_Duplicate_DockerApp_AreSkippedWithReason
[Fact] Apply_ProtectedEnvironment_WithoutPermission_IsSkipped
[Fact] Apply_NeedsVariablesEditAndAppsDeploy
[Theory] Apply_NoAppsOr101_400
```

- [ ] **Step 2:** Run the class. Expected: FAIL (404 or build error).
- [ ] **Step 3:** Implement, following `SecretService.ApplyAsync` (items stored first, then `AdvanceAsync(CancellationToken.None)`).
- [ ] **Step 4:** Run it plus `*SecretApplyTests` (unedited). Expected: PASS. Checkpoint.

### Task 7: Docker applications use variables

**Files:**
- Modify: `ComposeEnvFile.cs`, `DockerSecrets.cs`, `DockerValidators.cs`, `DockerAppErrors.cs`, `DockerMappings.cs`, `DockerContracts.cs`, `DockerAppService.cs`, `DockerAppRunService.cs`, `DockerAppRunExecutionService.cs`, `DockerTemplateRenderer.cs`
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/DockerTest/DockerVariableTests.cs`, `backend/Tests/TimeOps.Docker.Tests/{ComposeEnvFileTests,RealDockerTests}.cs`

**Interfaces (produces):**

```csharp
public const string VariablePrefix = "TIMEOPS_VAR_"; public static string WorkspaceVariable(string name);       // ComposeEnvFile
public static IReadOnlyList<string> CollectVariables(string compose);                                           // DockerSecrets
public static string HostCompose(string compose, IReadOnlyCollection<string> names, IReadOnlyCollection<string> variables);
public static string? EnvFile(IReadOnlyDictionary<string, string> secrets, IReadOnlyDictionary<string, string> inputs, IReadOnlyDictionary<string, string> variables);
// DockerAppResponse: + IReadOnlyList<string> VariableRefs, bool VariablesChanged; NeedsApply also true when VariablesChanged and Deployed
// DockerAppRunDetailResponse: + IReadOnlyList<AppliedVariableResponse> Variables. Error DOCKER_APP_VARIABLE_UNKNOWN
```

The list's `NeedsApply` is unchanged (it would cost a query per row). A template's non-secret input containing `${{ vars.` is refused: `"Variables cannot be used in template inputs yet."`

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] Apply_VariableInTheEnvFile_ReferenceInCompose      // "${TIMEOPS_VAR_API_URL}"; env file line TIMEOPS_VAR_API_URL="…"; detail.Variables has it
[Fact] Apply_SameNameSecretAndVariable_TwoEnvLines
[Fact] Apply_HostileValue_EscapedInEnvFile                 // "a\"b$HOME`id`\n#x"
[Fact] Save_UnknownName_400_SuggestsClosest; Save_HeldOnlyByASecret_IsUnknown
[Fact] Run_VariableDeletedSinceSave_FailsBeforeConnecting; Run_GroupScopedSinceSave_Fails
[Fact] ValueChange_NeedsApply_UntilApplied; NotDeployed_NeverNeedsApply
[Fact] TemplateTextInput_WithVariable_400
// RealDockerTests (skipped unless enabled)
[Fact] Variables_OnRealDocker_ExactBytes_AndChangeRecreates // once in environment:, once inside configs: content:; container id differs after the change
```

- [ ] **Step 2:** Run `*DockerVariableTests`. Expected: build fails.
- [ ] **Step 3:** Implement. Group checks run when either kind is referenced.
- [ ] **Step 4:** Run it plus `*DockerSecretTests`, `*DockerTemplateTests` and `TimeOps.Docker.Tests`. Expected: PASS.
- [ ] **Step 5:** Run the real Docker test with the variable named by `RealDockerTests.EnableVariable` set to `1`. If the `configs:` case does not recreate the container, stop and tell the user: the spec's label fallback rewrites the compose file, which is their decision. Record the result in `.claude/rules/docker.md`. Checkpoint.

### Task 8: Variables page

**Files:**
- Create: the frontend files of the File Map except `variable-picker.tsx` and `used-variables.tsx`
- Modify: `frontend/src/config/navigation.ts`, `frontend/src/lib/permissions.ts`, `frontend/src/components/secrets/secret-groups-sheet.tsx`, `frontend/src/@types/models/index.ts`, `frontend/src/@types/api.gen.ts` (generated), `frontend/src/hooks/api/use-secret-group.ts`
- Test: `frontend/src/routes/_app/variables/-index.test.tsx`, `frontend/src/lib/variable-name.test.ts`

**Interfaces (produces):** `variableReference(name: string): string` (`${{ vars.NAME }}`); `variableValueProblem(value: string): string | null` (same limits as the Api); `useGetVariableList`, `useCreateVariable`, `useUpdateVariable`, `useDeleteVariable`, `useApplyVariable` with the argument shapes of `use-secret.ts`; type `WorkspaceVariable`. Mutations invalidate the variable, group, application and Docker application queries.

- [ ] **Step 1:** Generate types: `pnpm install`; start the Api on a free port with a throwaway database
  (`Encryption__MasterKey=$(openssl rand -base64 32) ConnectionStrings__TimeOps="Data Source=<scratchpad>/gen.db" ASPNETCORE_URLS=http://localhost:5099 dotnet run --no-launch-profile --project Src/TimeOps.Api`, with `ASPNETCORE_ENVIRONMENT=Development`);
  `pnpm exec openapi-typescript http://localhost:5099/openapi/v1.json -o src/@types/api.gen.ts`; stop that Api. The diff shows only variable additions.
- [ ] **Step 2: Write the failing tests**

```ts
// variable-name.test.ts
expect(variableReference("API_URL")).toBe("${{ vars.API_URL }}")
it.each(["", "a\rb", "x ${{ secrets.DB }}", "é".repeat(2001)])("refuses %s", v => expect(variableValueProblem(v)).not.toBeNull())
expect(variableValueProblem("a\tb\nc")).toBeNull()
// -index.test.tsx
"shows each variable's value and group"
"filters by group"
"counts applications whose applied value differs"          // "1 need apply"; appliedValue null or equal is not counted
"disables delete while the variable is in use and says why"
"hides create, edit and delete without variables.edit"
"saves, then applies only the Kubernetes applications left checked"   // protected unchecked; Docker listed as "apply it from its page"
"shows a value with markup as text"                         // <img onerror> creates no element
```

- [ ] **Step 3:** `pnpm test -- variables variable-name`. Expected: FAIL.
- [ ] **Step 4:** Build the page from `/secrets`: same table, group filter, Groups sheet and dialogs. Value column: one line, truncated, copy button. Navigation: "Variables" directly above "Secrets" in "Security". Permission `variables.edit`: "Edit variables", "Create, change and delete variables."
- [ ] **Step 5:** `pnpm lint && pnpm typecheck && pnpm test && pnpm build`. Expected: PASS. Checkpoint.

### Task 9: Insert variable, run pages, "Variable group" labels

**Files:**
- Create: `frontend/src/components/apps/variable-picker.tsx`, `frontend/src/components/runs/used-variables.tsx`
- Modify: `app-form.tsx`, `docker-app-form.tsx`, `docker-apps/$appId.tsx`, `app-status-banner.tsx`, `applications/$appId.tsx`, `application-runs/$runId.tsx`, `docker-app-runs/$runId.tsx`; every file with a "Secret group" label (`grep -rniE "secret groups?" frontend/src`, leaving `api.gen.ts`); user-facing "secret group" messages in `backend/Src` (`grep -rniE "secret groups?" backend/Src --include='*.cs'`, strings only; error codes stay)
- Test: `frontend/src/components/apps/variable-picker.test.tsx`, `frontend/src/components/runs/used-variables.test.tsx`

**Interfaces:**
- Consumes: Task 8 hooks, `VariableRefs`, `VariablesChanged`, `Variables`.
- Produces: `<VariablePicker variables onInsert disabled? />`; `<UsedVariables variables={AppliedVariable[]} />` (renders nothing when empty).

The picker lists one variable per name, from the last attached group holding it, with its group badge and value. It has no group field: groups are picked where they are today.

- [ ] **Step 1: Write the failing tests**

```ts
"inserts ${{ vars.API_URL }}"
"lists only the value of the last attached group"
"searches by name, value and description"
"shows name, group and value of each applied variable"; "renders nothing without variables"
```

- [ ] **Step 2:** `pnpm test -- variable-picker used-variables`. Expected: FAIL.
- [ ] **Step 3:** Implement. "Insert variable" sits next to "Insert secret" in the three editors, not in template inputs. Pending reason text: `variables changed (API_URL, …)`.
- [ ] **Step 4:** Change the labels and messages. Update only test assertions that quote a changed message.
- [ ] **Step 5:** Frontend checks as in Task 8, then `dotnet test --solution TimeOps.slnx`. Expected: PASS.
- [ ] **Step 6:** Run the app and check by hand: create a variable, insert it, save, change it, see "variables changed", in light and dark. Checkpoint.

### Task 10: Docs and full verification

**Files:**
- Create: `docs/api/variables.md`, `docs/user-guide/variables.md` (linked from `docs/user-guide/README.md`)
- Modify: `AGENTS.md` (a "Workspace variables" decision; stay under 300 lines), `docs/api/{secrets,docker,permissions}.md`, `docs/ui.md`, `docs/application-delivery.md`, `docs/roadmap.md` (Variables built; the `variable_groups` rename as a backlog item), `docs/user-guide/docker-apps.md`, `.claude/rules/{docker,kubernetes}.md`

- [ ] **Step 1:** Write them. The user guide covers: variable or secret, how groups resolve, combining a variable with a secret in a Secret, a numeric field needs a chart value, when pods restart, `$${{` for literal text, the limits (4000 bytes; a value under 4 characters inside an existing Secret's longer text does not replace it), and that every member can read variables.
- [ ] **Step 2:** Run the `verify-change` skill. Expected: backend green on SQLite **and** Postgres, frontend green.
- [ ] **Step 3:** `git status --short` lists only files of this plan, and nothing is committed. Report results and the real Docker finding to the user.
