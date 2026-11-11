# Workspace Secrets Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Workspace-scoped, write-only secrets that applications reference as `${{ secrets.NAME }}`, delivered into
Kubernetes Secret objects, with store values always applied, automatic pod rollout and "save and apply" after a change.

**Architecture:** The engine (`TimeOps.Kubernetes`) gets a generic `Secrets/` folder: placeholder scan/substitute on
parsed YAML scalars, a set of "store values" that bypass Secret preservation, a checksum stamp for workloads, a leak
scanner and a masker. Infra owns the store (`workspace_secrets`, `ISecretProtector`), resolves values per run and
sequences post-change applies per cluster (`secret_apply_items`). The frontend adds a Secrets page and app-form tools.

**Tech Stack:** .NET 10, EF Core (SQLite + Postgres), YamlDotNet, KubernetesClient 21, React (Base UI), TanStack.

**Spec:** `docs/superpowers/specs/2026-11-11-workspace-secrets-design.md`

## Global Constraints

- Values only through `ISecretProtector` (purpose `workspace-secret`); never returned, logged, stored in a run, an
  error, a step message, `objects_json` or a warning (warnings name the secret, never the value).
- Names: trim → `-`/space/`.` → `_` → collapse `_` → upper case → `^[A-Z][A-Z0-9_]{0,99}$`; unique `(workspace_id, name)`.
- Values ≤ 32000 UTF-8 bytes, stored byte for byte (never trimmed); `Utf8Limit` rule.
- Syntax `${{ secrets.NAME }}` only (inner whitespace ignored); `$${{` escapes; wrong spellings are 400 with a suggestion.
- Substitution only on parsed YAML string scalars: Helm/OCI values (any string value, never keys); YAML sources only
  `stringData` values of `kind: Secret`.
- Store values always replace the cluster's value; chart-generated values keep today's preservation.
- `TimeOps.Kubernetes` stays free of TimeOps references; one active application run per cluster stays the rule.
- Migrations for both providers (`AddWorkspaceSecrets`); docs updated with each task; no commits.

## Review Focus

1. A value with quotes, `: `, `#`, newlines or a leading space keeps the YAML structure and arrives byte-exact.
2. A changed value lands while the live Secret holds the old one and `overwriteSecrets` is false (managed Secret,
   YAML `stringData`, chart-rendered Secret alike); a chart's own random password is still kept.
3. No value anywhere outside ciphertext and the cluster: logs, step/object messages, errors, warnings, responses.
4. Two applications on one cluster in one "save and apply": the second starts only after the first ends; an Api
   restart in between resumes the sequence; a manual start meanwhile gets today's `APP_CLUSTER_BUSY`.
5. Refused on save: `${{ X }}`, `${{ secret.X }}`, `${{ secrets.db-password }}`, unknown names, placeholders in YAML
   keys / Deployment `env.value` / ConfigMap; escaped `$${{` passes through untouched.

---

### Task 1: Engine — placeholders

**Files:** Create `backend/Src/TimeOps.Kubernetes/Secrets/SecretPlaceholders.cs`; test
`backend/Tests/TimeOps.Kubernetes.Tests/SecretPlaceholdersTests.cs`.

**Interfaces — Produces:**
- `record PlaceholderIssue(string Path, string Message)` (path like `auth.rootPassword` or `Secret/db stringData.URL`).
- `SecretPlaceholders.ScanValues(string valuesYaml) → (IReadOnlySet<string> Names, IReadOnlyList<PlaceholderIssue> Issues)`
- `SecretPlaceholders.ScanManifests(IReadOnlyList<Manifest>) → same` (only `stringData` of `kind: Secret` allowed).
- `SecretPlaceholders.SubstituteValues(string valuesYaml, IReadOnlyDictionary<string,string> values) → string` (YAML text for helm).
- `SecretPlaceholders.SubstituteManifests(IReadOnlyList<Manifest>, IReadOnlyDictionary<string,string>) → IReadOnlyList<Manifest>`.
- `SecretPlaceholders.Canonical(string inner) → string?` (suggestion: `secret.db-password` → `secrets.DB_PASSWORD`).

Name normalization lives here too (`SecretNames.Normalize(string) → string?`, `SecretNames.Pattern`), so the engine,
Application and tests share one table.

- [ ] Failing tests: `Normalize_Table` (theory: `" db-password "→DB_PASSWORD`, `"db  pass"→DB_PASS`, `"a.b-c"→A_B_C`,
  `"1KEY"→null`, `"mật"→null`, `""→null`, 101 chars→null); `Scan_WhitespaceInsideBraces_IsOneName`;
  `Scan_WrongSpellings_AreIssuesWithSuggestion` (`${{ X }}`, `${{ secret.X }}`, `${{ secrets.db-password }}`);
  `Scan_KeyPlaceholder_IsIssue`; `Scan_EscapedDollar_IsLiteral`; `ScanManifests_OutsideSecretStringData_IsIssue`
  (Deployment env value, ConfigMap, annotation, Secret `data`); `Substitute_ValueWithYamlMetacharacters_StaysOneString`
  (value `a: "b" # c\n d` and `" lead"` → parsed back equal, document shape unchanged); `Substitute_Embedded_InUrl`;
  `Substitute_Escape_LeavesLiteral` (`$${{ secrets.X }}` → `${{ secrets.X }}`); `Substitute_UnknownName_Throws`.
- [ ] Implement over YamlDotNet's representation model (values) and the manifests' `JsonObject` bodies; never on raw text.
- [ ] PASS: `dotnet test Tests/TimeOps.Kubernetes.Tests -- --filter-class "*SecretPlaceholdersTests"`.

### Task 2: Engine — store values win, rollout stamp, leaks, masking

**Files:** Modify `Apply/ApplyModels.cs` (`ApplyOptions` + `IReadOnlyCollection<string> StoreValues`, default empty),
`Apply/SecretPreserver.cs`, `Apply/ServerSideApplier.cs:348`; create `Secrets/RolloutStamp.cs`, `Secrets/LeakScanner.cs`,
`Secrets/ValueMask.cs`; tests `SecretPreserverTests` (extend), `RolloutStampTests`, `LeakScannerTests`, `ValueMaskTests`,
`ApplierApplyTests` (extend).

**Interfaces — Produces:**
- `SecretPreserver.Prepare(JsonObject rendered, JsonObject? live, bool overwrite, IReadOnlyCollection<string> storeValues)`:
  a key whose decoded value equals or contains a store value (length ≥ 4) is applied as rendered.
- `RolloutStamp.Apply(IReadOnlyList<Manifest>, IReadOnlyCollection<string> storeValues) → IReadOnlyList<Manifest>`:
  annotation `timeops.io/secrets-checksum` (SHA-256 hex of sorted `(secret, key, value)` read by the pod spec) on
  Deployment / StatefulSet / DaemonSet pod templates and CronJob job templates; references via `env.valueFrom.secretKeyRef`,
  `envFrom.secretRef`, `volumes[].secret`, `projected.sources[].secret`; workloads reading none are untouched.
- `LeakScanner.Find(IReadOnlyList<Manifest>, IReadOnlyDictionary<string,string> namedValues) → IReadOnlyList<(string Object, string SecretName)>`
  (search every string outside Secret `data`/`stringData`; values < 4 chars ignored).
- `ValueMask(IEnumerable<string> values)`: `string Mask(string text)` replaces values ≥ 4 chars by `****`, longest first.

- [ ] Failing tests: `Prepare_StoreValue_ReplacesLiveValue_EvenWithoutOverwrite`; `Prepare_ChartRandomValue_StillKept`;
  `Prepare_StoreValueEmbeddedInKey_Replaces`; `Apply_ChangedStoreValue_LandsOnLiveSecret` (stub API, live old value);
  `Stamp_WorkloadReadingSecret_GetsChecksum_ChangesWithValue`; `Stamp_UnrelatedWorkload_Untouched`; `Stamp_Job_Untouched`;
  `Leak_EnvValue_And_ConfigMap_Reported_SecretDataNot`; `Mask_LongestFirst_ShortIgnored`.
- [ ] Implement; `Ownership`/plan behaviour unchanged when `StoreValues` is empty.
- [ ] PASS: `dotnet test Tests/TimeOps.Kubernetes.Tests`.

### Task 3: Domain, DB, migrations

**Files:** Create `Domains/Entities/WorkspaceSecret.cs`, `Domains/Entities/SecretApplyItem.cs`,
`Domains/Repositories/IWorkspaceSecretRepository.cs`, `Infra/Repos/WorkspaceSecretRepository.cs`,
`Infra/Configurations/WorkspaceSecretConfiguration.cs`; modify `App.cs`, `AppRun.cs`, `AppConfiguration.cs`,
`ISecretProtector.cs` (`SecretPurposes.WorkspaceSecret = "workspace-secret"`); migrations `AddWorkspaceSecrets` ×2;
`docs/database.md`. Test `FeatureTests/SecretStoreTest/WorkspaceSecretRepositoryTests.cs`.

**Interfaces — Produces:**
- `WorkspaceSecret(Guid workspaceId, string name, string? description, string valueCiphertext, string createdBy, DateTime now)`;
  `SetValue(string ciphertext, string actor, DateTime now)` (+1 `Version`); `SetDescription(string?, actor, now)`;
  constants `NameMaxLength = 100`, `DescriptionMaxLength = 500`, `ValueMaxBytes = 32000`, `ValueCiphertextMaxLength = 45000`.
- `App.SetSecrets(IReadOnlyList<string> refs, string? managedSecretName, IReadOnlyList<string> managedSecretKeys)`;
  columns `secret_refs` (JSON, 4000), `managed_secret_name` (253), `managed_secret_keys` (JSON, 4000);
  `AppSnapshot` + `ManagedSecretName`, `ManagedSecretKeysJson`.
- `AppRun`: `managed_secret_name`, `managed_secret_keys`, `secret_versions` (JSON `{NAME: version}`, 4000),
  `warnings` (JSON string list, 8000); `RecordSecrets(string versionsJson)`, `RecordWarnings(string json)`.
- `SecretApplyItem(Guid workspaceId, Guid secretId, Guid appId, Guid clusterId, Guid fromRunId, int order, DateTime now)`,
  `Status` pending | started | skipped | failed, `RunId?`, `Reason?` (500); table `secret_apply_items`, index
  `(status, cluster_id, order)`.
- `IWorkspaceSecretRepository`: `FindAsync(ws, id)`, `FindByNameAsync(ws, name)`, `ListAsync(ws)`, `ListByNamesAsync(ws, names)`,
  `NameExistsAsync(ws, name)`; `IAppRepository`: `ListUsingSecretAsync(ws, name)`, `FindLastSuccessfulApplyAsync(ws, appId)`,
  apply-item methods `AddApplyItemsAsync`, `ListPendingApplyItemsAsync()` (worker, all workspaces), `FindApplyItemByRunAsync(runId)`.

- [ ] Failing test `WorkspaceSecret_RoundTrips_NameUniquePerWorkspace` (SQLite + Postgres via the suite).
- [ ] Entities, configurations, migrations (check generated SQL: no data loss, defaults `[]` for new JSON columns).
- [ ] PASS + full suite.

### Task 4: Secrets API

**Files:** Contracts `Contracts/Secrets/SecretContracts.cs`; Application `Features/Secrets/{ISecretService, SecretErrors,
SecretMappings, Validators/SecretValidators}.cs`; Infra `Services/Secrets/SecretService.cs`; Api `Endpoints/SecretEndpoints.cs`;
`docs/api/secrets.md`. Tests `FeatureTests/SecretStoreTest/SecretTests.cs`.

**Interfaces — Produces:** routes and bodies of the spec's API table (+ `POST /secrets/{id}/apply` in Task 7);
`SecretErrors.Codes`: `SECRET_NOT_FOUND`, `SECRET_NAME_TAKEN`, `SECRET_IN_USE`; `WorkspaceSecretResponse { id, name,
description, version, createdAt, updatedAt, updatedBy, usedBy: [{ appId, appName, clusterName, appliedVersion? }] }`.

- [ ] Failing tests: `Create_NormalizesName` (`" db-password "` → `DB_PASSWORD`); `Create_InvalidName_IsBadRequest`;
  `Create_NormalizedCollision_IsConflict`; `Create_StoresOnlyCiphertext_ValueNeverReturned` (response JSON has no
  value; DB column starts `dp1:`); `Create_ValueKeptByteExact` (leading space, trailing newline: decrypt in test);
  `Create_ValueOverByteLimit_IsBadRequest`; `SetValue_BumpsVersion`; `Delete_InUse_IsConflictNamingApps`; `List_UsedBy`.
- [ ] Implement (validator calls `SecretNames.Normalize`; service re-normalizes; `Utf8Limit` on value).
- [ ] PASS.

### Task 5: Applications reference secrets

**Files:** `AppContracts.cs` (requests + `ManagedSecretName`, `ManagedSecretKeys`; response + `SecretRefs`,
`ManagedSecretName`, `ManagedSecretKeys`, `SecretsChanged`), `AppValidators.cs` (placement issues →
`VALIDATION_FAILED` details on `yaml` / `valuesYaml`), `AppService.cs` (unknown names → `APP_SECRET_UNKNOWN` 400 with
suggestion; `SetSecrets`; `SecretsChanged` from the last successful apply's `secret_versions` vs current versions),
`AppErrors.cs`, `docs/api/applications.md`. Tests `AppTest/AppSecretReferenceTests.cs`.

- [ ] Failing tests: `Create_ValuesReference_StoresRefs`; `Create_UnknownSecret_IsBadRequestWithSuggestion`;
  `Create_WrongSpelling_IsBadRequest` (theory over Review Focus 5); `Create_YamlPlaceholderInDeploymentEnv_IsBadRequest`;
  `Create_ManagedSecret_UnknownKey_IsBadRequest`; `Get_SecretsChanged_AfterValueChange` (needs Task 6 run → mark
  `[Fact(Skip)]` until Task 6 lands, then enable).
- [ ] Implement; managed Secret default name `<app>-secrets` when keys are given and the name is empty.
- [ ] PASS.

### Task 6: Runs resolve secrets

**Files:** `AppRunExecutionService.cs` (resolve, substitute, managed Secret, stamp, store values, leaks, masks,
versions), `AppRunReporter.cs` (`ValueMask` on `Line`, step messages, `FinishAsync` error; object-result messages are masked before `objects_json` is written), `AppRunService.cs`
(snapshot carries managed Secret; detail returns `warnings`), `AppRunContracts.cs` (+ `Warnings`), `docs/kubernetes.md`.
Tests `AppTest/AppRunSecretTests.cs`.

Order inside a run after Render: substitute (values before helm, manifests after the YAML renderer) → add managed
Secret (`kind: Secret`, `stringData` = keys → values, namespace = app's) → `RolloutStamp.Apply` → `LeakScanner` →
plan/apply with `ApplyOptions.StoreValues`. A referenced secret missing at execution → run failed
"Secret `X` no longer exists. Nothing was applied." before connecting.

- [ ] Failing tests: `Run_HelmValues_RendererGetsValue_RunStoresNone` (FakeManifestRenderer request has the value;
  run row, logs, snapshot hold none); `Run_YamlStringData_SecretAppliedWithValue`; `Run_ManagedSecret_CreatedAndInventoried`;
  `Run_ChangedValue_ReplacesLiveSecret` (stub live old value, `overwriteSecrets` false); `Run_ChangedValue_ChangesChecksum`;
  `Run_LeakOutsideSecret_IsWarningNotFailure` (FakeManifestRenderer chart mode renders the value into a ConfigMap);
  `Run_RenderErrorEchoingValue_IsMasked` (renderer fails with a message containing the value);
  `Run_DeletedSecret_FailsBeforeConnect`; `Run_RecordsSecretVersions`; enable Task 5's `Get_SecretsChanged_AfterValueChange`.
- [ ] Implement (FakeManifestRenderer gains a "chart renders values into a Secret / ConfigMap" mode for these tests).
- [ ] PASS + full suite.

### Task 7: Save and apply

**Files:** `SecretService` + `ISecretService.ApplyAsync(ws, secretId, ApplySecretRequest { appIds }, actor)`;
`Infra/Services/Secrets/SecretApplySequencer.cs` (`AdvanceAsync(CancellationToken)`: for each cluster with pending
items and no active run, start the next item in `order` via `IAppRunService.StartAsync(..., fromRunId)`; a busy
cluster leaves it pending); called after `ApplyAsync`, after every application run ends (`AppRunWorker`), and on the
worker's sweep at startup. Endpoint `POST /secrets/{id}/apply`; response `[{ appId, status, runId?, reason? }]`.
Tests `SecretStoreTest/SecretApplyTests.cs`.

- [ ] Failing tests: `Apply_TwoAppsSameCluster_SecondStartsAfterFirstEnds`; `Apply_AppsOnTwoClusters_RunInParallel`;
  `Apply_NeverApplied_IsSkipped`; `Apply_LastApplyFailed_UsesLastSuccessfulSnapshot`;
  `Apply_UnappliedYamlEdit_NotShipped` (edit app YAML, apply secret, rendered YAML = old snapshot);
  `Apply_RestartBetween_Resumes` (new factory scope runs `AdvanceAsync` on startup);
  `ManualStart_DuringSequence_IsClusterBusy`; `Apply_OneFails_OthersContinue`.
- [ ] Implement; `docs/api/secrets.md` apply row; `.claude/rules/jobs.md` (sequencer note).
- [ ] PASS + full suite.

### Task 8: Frontend

`pnpm gen:api` (temp Api on 5055 with `ConnectionStrings__TimeOps` pointing to a scratch file; stop by PID).
`lib/secret-name.ts` (`normalizeSecretName`, same table as Task 1 in a comment), `services/api/secret-service.ts`,
`hooks/api/use-secret.ts`, `routes/_app/secrets/index.tsx` (list, create dialog with "will be saved as" preview,
masked value textarea, set-new-value dialog listing apps with checkboxes, default "Save and apply", results with run
links, the database-password note from the spec, delete type-to-confirm), navigation "Secrets" under Infrastructure, app form "Insert secret" picker + managed
Secret section + env-var hint, app detail "secrets changed" banner, run detail warnings. Checks:
`pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"`.

### Task 9: Docs and review

`docs/ui.md`, `docs/roadmap.md` (secret store done; ESO next), `docs/kubernetes.md`, `.claude/rules/kubernetes.md`
(store values, placeholders, stamp), `AGENTS.md` Decisions row (workspace secrets); full suite on SQLite and Postgres;
`convention-reviewer`; whole-branch review (opus); one fix pass.
