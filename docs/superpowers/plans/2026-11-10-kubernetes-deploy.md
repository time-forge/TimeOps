# Kubernetes deploy (Applications) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deploy Helm charts or plain YAML to a TimeOps-provisioned k3s cluster as **Applications**: render with
`helm template`, plan with server-side-apply dry-run, apply, wait for health, prune, with live logs.

**Architecture:** New engine project `TimeOps.Kubernetes` (no DB; Helm CLI via CliWrap, manifest parsing/ordering,
discovery, server-side apply, health, prune). Infra joins it with the Provisioning SSH engine (tunnel to 6443) and the
DB (clusters, applications, application runs). Application runs reuse the provisioning run infrastructure (queue,
lease worker, log buffer, SignalR `/hubs/runs`) with their own tables.

**Tech Stack:** .NET 10, KubernetesClient 21.0.8, CliWrap (latest 3.x at least 24 h old), YamlDotNet 16.3.0, SSH.NET
(`ForwardedPortLocal`), EF Core (SQLite + Postgres), React + TanStack + shadcn/Base UI.

**Spec:** `docs/superpowers/specs/2026-11-10-kubernetes-deploy-design.md` (approved 2026-11-10).

## Global Constraints

- `TimeOps.Kubernetes` references no TimeOps project (not Provisioning), no EF Core, no ASP.NET. Allowed packages:
  KubernetesClient, CliWrap, YamlDotNet, `Microsoft.Extensions.*.Abstractions`.
- Naming: entities `App`, `AppRun`, `AppRunLog`, `Cluster`, `ClusterNode`; tables `clusters`, `cluster_nodes`,
  `applications`, `application_runs`, `application_run_logs`; API `/workspaces/{ws}/clusters`,
  `/workspaces/{ws}/applications`, `/workspaces/{ws}/application-runs`; UI page "Applications"; error codes
  `CLUSTER_*` and `APP_*`. The word "Release" is reserved (later feature).
- Server-side apply: `fieldManager: "timeops"`, `force: true` only on owned objects; plan = `dryRun: "All"`.
- Ownership: label `timeops.io/app=<app id>`, annotation `timeops.io/revision=<n>`.
- Never prune or uninstall `Namespace` or `CustomResourceDefinition`.
- Chart sources need a version; values ≤ 64000 chars; plain YAML ≤ 64000 chars; release name DNS-1123 ≤ 53;
  namespace DNS label ≤ 63; `timeoutSeconds` 30–3600 (default 300).
- No value, Secret data, kubeconfig or token in logs, step messages, diffs or errors. Secret diffs list key names only.
- Existing data keys of an existing owned Secret keep the cluster's value unless `overwriteSecrets: true`.
- Kubeconfig is never stored: read per run with `sudo -n cat /etc/rancher/k3s/k3s.yaml` over SSH; API reached through
  an SSH local forward 127.0.0.1:<random> → 127.0.0.1:6443.
- Helm binary: option `Kubernetes:HelmPath` (default `helm`); missing → `APP_HELM_MISSING`-style clear error, never a
  download. Values file: private temp file (0600), deleted after.
- One active application run per cluster; cross check with provisioning runs on the cluster's servers (409).
- Repo rules apply: services never inject `AppDbContext`; repositories take `workspaceId`; UTC `DateTime`; no magic
  strings; migrations for SQLite **and** Postgres; agents never commit (leave changes uncommitted).

## Review Focus

1. Render fails (unknown repo, wrong version, chart error) → step "Render" fails with helm's stderr (no values), nothing
   applied — test in Task 2 (`Render_HelmFails_ThrowsWithStderr`) and Task 10 (`Run_RenderFails_NothingApplied`).
2. Server user without passwordless sudo → kubeconfig unreadable → `CLUSTER_KUBECONFIG_UNREADABLE` with a hint, not a
   500 — Task 8 (`Test_SudoFails_IsKubeconfigUnreadable`).
3. Re-apply with no change → every object `unchanged`, no prune, revision still increments, run succeeds — Task 4
   (`Plan_SameObject_IsUnchanged`) and Task 10 (`Run_ApplyTwice_SecondIsUnchanged`).
4. Cancel or failure mid-apply → inventory saved = previous ∪ applied so far (nothing orphaned) — Task 10
   (`Run_FailsMidApply_InventoryKeepsAppliedObjects`).
5. Namespaced object without `metadata.namespace` gets the application namespace; cluster-scoped object ignores a
   namespace — Task 3 (`Normalize_NamespacedWithoutNamespace_UsesAppNamespace`, `Normalize_ClusterScoped_DropsNamespace`).

---

## File Structure

```
backend/Src/TimeOps.Kubernetes/                     (new engine project)
  Manifests/Manifest.cs, ManifestParser.cs, ManifestOrder.cs, HelmHooks.cs
  Rendering/IManifestRenderer.cs, RenderRequest.cs, HelmCli.cs, HelmOptions.cs, HelmTemplateRenderer.cs, RawYamlRenderer.cs
  Connection/IClusterSession.cs, ClusterSession.cs
  Discovery/ResourceDiscovery.cs, ResourceRef.cs
  Apply/IManifestApplier.cs, ApplyModels.cs, ServerSideApplier.cs, ObjectDiff.cs, SecretPreserver.cs, Ownership.cs, IApplyReporter.cs
  Health/HealthChecks.cs, HealthWaiter.cs
backend/Tests/TimeOps.Kubernetes.Tests/             (new: unit tests, stub Kubernetes API handler, fake helm script)
backend/Src/TimeOps.Provisioning/Ssh/               (+ local port forward)
backend/Src/TimeOps.Domains/Entities/               Cluster.cs, App.cs, AppRun.cs, AppRunLog.cs (+ repositories)
backend/Src/TimeOps.Application/Features/Clusters/  IClusterService, ClusterErrors, mappings, validators
backend/Src/TimeOps.Application/Features/Apps/      IAppService, IAppRunService, IAppRunExecutionService, AppErrors, ...
backend/Src/TimeOps.Application/Abstractions/IClusterConnector.cs
backend/Src/TimeOps.Infra/Kubernetes/SshTunnelClusterConnector.cs
backend/Src/TimeOps.Infra/Services/{Clusters,Apps}/, Repos/, Configurations/
backend/Src/TimeOps.Infra/Services/Runs/RunLogChunker.cs   (extracted from RunReporter, shared)
backend/Src/TimeOps.Api/Endpoints/ClusterEndpoints.cs, AppEndpoints.cs, AppRunEndpoints.cs; Workers/AppRunWorker.cs; Hubs/RunsHub.cs (+ app runs)
frontend/src/routes/_app/applications/, clusters (real data), components/apps/
docs/kubernetes.md, docs/api/clusters.md, docs/api/applications.md, .claude/rules/kubernetes.md
```

---

### Task 1: Engine project and manifest parsing/ordering

**Files:**
- Create: `backend/Src/TimeOps.Kubernetes/TimeOps.Kubernetes.csproj`, `Manifests/Manifest.cs`, `Manifests/ManifestParser.cs`, `Manifests/ManifestOrder.cs`, `Manifests/HelmHooks.cs`
- Create: `backend/Tests/TimeOps.Kubernetes.Tests/TimeOps.Kubernetes.Tests.csproj`, `ManifestParserTests.cs`, `ManifestOrderTests.cs`
- Modify: `backend/TimeOps.slnx`, `backend/Directory.Packages.props` (KubernetesClient 21.0.8, CliWrap), `AGENTS.md` (layout + dependency rule), create `.claude/rules/kubernetes.md` (paths `backend/Src/TimeOps.Kubernetes/**`)

**Interfaces:**
- Produces: `public sealed record Manifest(string ApiVersion, string Kind, string Name, string? Namespace, JsonObject Body, HookPhase? Hook)` with `Group`, `Version` properties and `Key` (`"{group}/{kind}/{namespace}/{name}"`); `public enum HookPhase { PreInstall, PreUpgrade, PostInstall, PostUpgrade, Test }`; `static IReadOnlyList<Manifest> ManifestParser.Parse(string yaml)`; `static IReadOnlyList<Manifest> ManifestOrder.Sort(IEnumerable<Manifest>)`; `static int ManifestOrder.Rank(string group, string kind)`.

- [ ] **Step 1: Write failing tests**
  - `Parse_MultiDocument_SkipsEmptyAndCommentOnlyDocs` (3 docs incl. `---` blank and `# only comment` → 2 manifests).
  - `Parse_KeepsUnknownFields` (a CRD custom resource with `spec.foo.bar: 1` → `Body["spec"]["foo"]["bar"]` is `1`, number).
  - `Parse_MissingKindOrName_Throws` (`ManifestFormatException` naming the document index).
  - `Parse_HelmHookAnnotation_SetsHook` (`helm.sh/hook: pre-install,pre-upgrade` → `HookPhase.PreInstall`; `test` → `Test`).
  - `Sort_FollowsSpecOrder` (input shuffled: Ingress, Deployment, Service, ConfigMap, Namespace, CRD, ServiceAccount, PVC, custom `Widget` → Namespace, CRD, ServiceAccount, ConfigMap, PVC, Service, Deployment, Ingress, Widget).
- [ ] **Step 2: Run** `~/.dotnet/dotnet test --project Tests/TimeOps.Kubernetes.Tests` — Expected: FAIL (types missing).
- [ ] **Step 3: Implement** parser with YamlDotNet `YamlStream` → JSON (`JsonObject`), keeping scalar types (YAML 1.2 core: quoted = string; plain true/false/int/float/null inferred, same rules as `HelmValues` in Provisioning — copy, do not reference). Order ranks per spec "Order" row.
- [ ] **Step 4: Run tests** — Expected: PASS. **Step 5:** leave uncommitted (AGENTS.md).

### Task 2: Helm CLI and renderers

**Files:**
- Create: `Rendering/IManifestRenderer.cs`, `RenderRequest.cs`, `HelmOptions.cs`, `HelmCli.cs`, `HelmTemplateRenderer.cs`, `RawYamlRenderer.cs`
- Test: `Tests/TimeOps.Kubernetes.Tests/HelmTemplateRendererTests.cs`, `Fixtures/fake-helm.sh` (records args and the values file mode to a file given by env `FAKE_HELM_LOG`, prints `Fixtures/rendered.yaml`, exits with `FAKE_HELM_EXIT`)

**Interfaces:**
- Produces: `public enum ChartSourceType { HelmRepo, Oci, Yaml }`; `public sealed record RenderRequest(ChartSourceType Source, string ReleaseName, string Namespace, string? RepoUrl, string? Chart, string? Version, string? ValuesYaml, string? Yaml, string? KubeVersion)`; `public sealed record RenderResult(IReadOnlyList<Manifest> Manifests, string? HelmVersion)`; `interface IManifestRenderer { Task<RenderResult> RenderAsync(RenderRequest request, CancellationToken ct); }`; `HelmTemplateRenderer : IManifestRenderer` (handles HelmRepo/Oci, delegates Yaml to `RawYamlRenderer`); `public sealed class RenderException(string message)`; `HelmOptions { string HelmPath = "helm"; int TimeoutSeconds = 120 }`.

- [ ] **Step 1: Failing tests**
  - `Render_HelmRepo_PassesExpectedArgs`: args == `template web nginx --repo https://charts.example --version 15.0.0 -n apps -f <tmp> --include-crds --kube-version v1.37.1`.
  - `Render_Oci_UsesReferenceWithoutRepo`: `template web oci://reg.example/charts/nginx --version 1.0.0 ...` (no `--repo`).
  - `Render_ValuesFile_IsPrivateAndDeleted`: logged mode `600`; file gone after render.
  - `Render_HelmFails_ThrowsWithStderr`: exit 1 + stderr `Error: chart "x" not found` → `RenderException` containing that text and not the values.
  - `Render_HelmMissing_ThrowsClearMessage`: `HelmPath` = `/nonexistent/helm` → `RenderException("helm not found: /nonexistent/helm (Kubernetes:HelmPath)")`.
  - `Render_Yaml_ParsesWithoutHelm`.
  - `Render_Timeout_Throws` (fake helm sleeps; `TimeoutSeconds = 1`).
- [ ] **Step 2:** run — FAIL. **Step 3:** implement with CliWrap `Cli.Wrap(path).WithArguments(args => …)`, `WithValidation(None)`, buffered stdout/stderr, linked timeout CTS; values written with `File.Create` + `UnixFileMode.UserRead|UserWrite` before content. **Step 4:** PASS.

### Task 3: Cluster session, discovery, normalization

**Files:**
- Create: `Connection/IClusterSession.cs`, `Connection/ClusterSession.cs`, `Discovery/ResourceRef.cs`, `Discovery/ResourceDiscovery.cs`
- Test: `Tests/.../StubKubernetesApi.cs` (a `DelegatingHandler` serving canned JSON per method+path and recording requests), `DiscoveryTests.cs`

**Interfaces:**
- Produces: `interface IClusterSession : IAsyncDisposable { IKubernetes Client { get; } ResourceDiscovery Discovery { get; } Task<string> ServerVersionAsync(CancellationToken ct); }`; `static ClusterSession ClusterSession.FromKubeconfig(string kubeconfigYaml, Uri? serverOverride, params DelegatingHandler[] handlers)` (`BuildConfigFromConfigFile(stream)`, `new Kubernetes(config, handlers)`); `public sealed record ResourceRef(string Group, string Version, string Plural, bool Namespaced)`; `Task<ResourceRef> ResourceDiscovery.ResolveAsync(string apiVersion, string kind, CancellationToken ct)` (core `/api/v1`, others `/apis/{group}/{version}`, cached); `Manifest ResourceDiscovery.Normalize(Manifest m, ResourceRef r, string appNamespace)`; `public sealed class UnknownKindException`.

- [ ] **Step 1: Failing tests** `Resolve_CoreKind_UsesApiV1`, `Resolve_GroupKind_UsesApis`, `Resolve_IsCachedPerGroupVersion` (one request for two kinds), `Resolve_UnknownKind_Throws` (message names `apiVersion/kind`), `Normalize_NamespacedWithoutNamespace_UsesAppNamespace`, `Normalize_ClusterScoped_DropsNamespace`, `FromKubeconfig_ServerOverride_ReplacesServerUrl`.
- [ ] **Step 2:** FAIL. **Step 3:** implement (raw GET through `Client.HttpClient` or generic list helper; parse `resources[].kind/name/namespaced`, skip subresources containing `/`). **Step 4:** PASS.

### Task 4: Server-side apply, plan diff, ownership, secrets

**Files:**
- Create: `Apply/ApplyModels.cs`, `Apply/Ownership.cs`, `Apply/ObjectDiff.cs`, `Apply/SecretPreserver.cs`, `Apply/IApplyReporter.cs`, `Apply/IManifestApplier.cs`, `Apply/ServerSideApplier.cs`
- Test: `ApplierPlanTests.cs`, `ObjectDiffTests.cs`, `SecretPreserverTests.cs`

**Interfaces:**
- Produces: `public enum ObjectAction { Create, Update, Unchanged, Conflict, Prune, Kept, Delete }`; `public sealed record ObjectResult(string Key, ObjectAction Action, IReadOnlyList<string> ChangedPaths, string? Message)`; `public sealed record InventoryItem(string ApiVersion, string Kind, string? Namespace, string Name)`; `public sealed record ApplyOptions(Guid AppId, int Revision, string Namespace, bool AdoptExisting, bool OverwriteSecrets, TimeSpan HealthTimeout)`; `public sealed record ApplyOutcome(IReadOnlyList<ObjectResult> Results, IReadOnlyList<InventoryItem> Inventory, bool Succeeded, string? Error)`; `interface IApplyReporter { void Line(string text); Task StepAsync(string name, CancellationToken ct); }`; `interface IManifestApplier { Task<ApplyOutcome> PlanAsync(IClusterSession s, IReadOnlyList<Manifest> m, IReadOnlyList<InventoryItem> previous, ApplyOptions o, IApplyReporter r, CancellationToken ct); Task<ApplyOutcome> ApplyAsync(...same); Task<ApplyOutcome> UninstallAsync(IClusterSession s, IReadOnlyList<InventoryItem> inventory, ApplyOptions o, IApplyReporter r, CancellationToken ct); }`.

- [ ] **Step 1: Failing tests** (stub API from Task 3)
  - `Plan_Missing_IsCreate` (GET 404 → dry-run PATCH sent with `dryRun=All`, `fieldManager=timeops`, `force=true`, content type `application/apply-patch+yaml`; label + annotation present in body).
  - `Plan_SameObject_IsUnchanged` (dry-run result equals live ignoring `metadata.managedFields/resourceVersion/generation/uid/creationTimestamp` and `status`).
  - `Plan_ChangedImage_ListsPath` (`spec.template.spec.containers[0].image`).
  - `Plan_ExistingNotOwned_IsConflict` and `Apply_Conflict_FailsWithoutAdopt`; `Apply_Conflict_AdoptExisting_Applies`.
  - `Plan_Secret_ListsKeyNamesOnly` (changed path `data.password`, message never contains the value).
  - `Apply_ExistingSecret_KeepsClusterValues` (live `data.password=b2xk`; rendered `bmV3` → applied body has `b2xk`; new key `token` added; action lists `password` as kept).
  - `Apply_OverwriteSecrets_UsesRendered`.
  - `Plan_PreviousInventoryMinusRender_IsPrune_ExceptNamespaceAndCrd` (Namespace and CRD → `Kept`).
  - `Plan_NeverSendsNonDryRunRequests` (stub records no PATCH without `dryRun`, no DELETE).
- [ ] **Step 2:** FAIL. **Step 3:** implement; order with `ManifestOrder`; Secrets: merge live `data` keys into the body before apply unless `OverwriteSecrets` (`stringData` converted to `data` first). **Step 4:** PASS.

### Task 5: Apply phases, hooks, health, prune, uninstall

**Files:**
- Create: `Health/HealthChecks.cs`, `Health/HealthWaiter.cs`; extend `ServerSideApplier.cs`
- Test: `HealthChecksTests.cs`, `ApplierApplyTests.cs`

**Interfaces:**
- Consumes: Task 4 types. Produces: `public enum Health { Healthy, Progressing, Degraded }`; `static (Health Health, string Detail) HealthChecks.Evaluate(JsonObject live)`; `HealthWaiter.WaitAsync(IClusterSession, IReadOnlyList<Manifest>, TimeSpan timeout, IApplyReporter, CancellationToken)`.

- [ ] **Step 1: Failing tests**
  - Health per kind (spec "Health" row): `Deployment_AllAvailable_Healthy`, `Deployment_OldGeneration_Progressing` (detail `"1/3 ready"`), `StatefulSet_RevisionMismatch_Progressing`, `DaemonSet_Ready_Healthy`, `Job_Failed_Degraded`, `Pvc_Bound_Healthy`, `ConfigMap_Healthy`.
  - `Apply_Order_PreHooksThenMainThenPostHooks` (recorded PATCH order); `Apply_TestHooks_Skipped`; `Apply_ExistingHookJob_DeletedFirst`; `Apply_HooksNotInInventory`.
  - `Apply_CrdThenWaitEstablishedThenCustomResource`.
  - `Apply_CreatesMissingNamespace_NeverInInventoryForPrune` (namespace created when missing; pruning later keeps it).
  - `Apply_Prunes_ReverseOrder_AfterHealthy`.
  - `Apply_HealthTimeout_FailsWithDetail` (`"Deployment apps/web: 1/3 ready after 30s"`).
  - `Apply_ImmutableFieldError_FailsWithApiMessage` (422 body message surfaced).
  - `Uninstall_DeletesReverseOrder_KeepsNamespaceAndCrd`; `Uninstall_AlreadyGone_IsOk` (404 = deleted).
  - `Apply_FailsMidway_InventoryIsPreviousUnionApplied`.
- [ ] **Step 2:** FAIL. **Step 3:** implement (watch-free polling every 2 s within the timeout is acceptable; log progress only when it changes). **Step 4:** PASS.

### Task 6: SSH local port forward (Provisioning)

**Files:**
- Modify: `backend/Src/TimeOps.Provisioning/Ssh/SshModel.cs` (+ `ILocalForward`, `IRemoteShell.ForwardLocalAsync`), `Ssh/SshNetConnector.cs` (SSH.NET `ForwardedPortLocal("127.0.0.1", 0, host, port)`)
- Modify: `backend/Tests/TimeOps.IntegrationTests/Infrastructure/Fakes/FakeSshConnector.cs` (fake forward returns a configured local port)
- Test: `backend/Tests/TimeOps.Provisioning.Tests/LocalForwardTests.cs` (only argument validation; SSH.NET itself is covered by the manual/E2E check)

**Interfaces:**
- Produces: `public interface ILocalForward : IAsyncDisposable { int LocalPort { get; } }`; `Task<ILocalForward> IRemoteShell.ForwardLocalAsync(string remoteHost, int remotePort, CancellationToken ct)` (loopback only; `remoteHost` must be `127.0.0.1` or `localhost`, `remotePort` 1–65535, else `ArgumentException`).
- [ ] Steps: failing validation tests → implement → PASS; update `.claude/rules/provisioning.md` SSH section (forward is loopback-only, owned by the shell, closed on dispose).

### Task 7: Domain, DB, repositories, migrations

**Files:**
- Create: `Domains/Entities/Cluster.cs` (+ `ClusterNode`), `App.cs`, `AppRun.cs`, `AppRunLog.cs`; `Domains/Repositories/IClusterRepository.cs`, `IAppRepository.cs` (apps + runs + logs)
- Create: `Infra/Configurations/ClusterConfiguration.cs`, `AppConfiguration.cs`, `AppRunConfiguration.cs`; `Infra/Repos/ClusterRepository.cs`, `AppRepository.cs`
- Create: migrations `AddApplications` in `Migrations.Sqlite` and `Migrations.Postgres`; Modify: `docs/database.md`
- Test: `IntegrationTests/FeatureTests/AppTest/AppRepositoryTests.cs`

**Interfaces:**
- Produces: entity constants (`NameMaxLength = 100` cluster, `ReleaseNameMaxLength = 53`, `NamespaceMaxLength = 63`, `ValuesMaxLength = 64000`, `YamlMaxLength = 64000`, `InventoryMaxLength = 256000`, `RepoUrlMaxLength = 500`, `ChartMaxLength = 200`, `VersionMaxLength = 100`); `App.RecordApply(int revision, string inventoryJson, DateTime now)`; `AppRun` mirrors `ProvisionRun` (status, owner, lease, counts: `CountCreated/Updated/Unchanged/Conflict/Pruned/Failed`, snapshot fields, `Mode` enum `Plan|Apply|Uninstall`); repository methods: `IClusterRepository.FindAsync(ws,id)`, `ListAsync(ws, ...)`, `NameExistsAsync`, `IsServerInClusterAsync(ws, serverId)`, `HasAppsAsync(ws, clusterId)`; `IAppRepository.FindAsync`, `ListAsync(ws, AppFilter, skip, take)` (paged like servers, `OrderByProperty`), `NameExistsAsync(ws, clusterId, ns, name, exceptId)`, `TryAddRunAsync(AppRun)` (unique filtered index active per cluster → false), `FindRunAsync`, `ListRunsAsync`, `TryClaimRunAsync`, `RenewLeaseAsync`, `InterruptExpiredAsync`, `ListQueuedRunIdsAsync`, log chunk add/list; `IRunRepository.HasActiveRunOnServersAsync(ws, serverIds)`.
- [ ] Steps: failing tests (`TryAddRun_SecondActiveOnCluster_ReturnsFalse`, `List_Apps_FilterAndSort`, `Cluster_WithNode_RoundTrips`) → implement → add migrations (`dotnet ef migrations add AddApplications` for both, PATH/DOTNET_ROOT per CLAUDE.md) → PASS on SQLite; update `docs/database.md` (ERD, columns, indexes: `clusters (workspace_id, name)` unique, `cluster_nodes (workspace_id, server_id)`, `applications (workspace_id, cluster_id, namespace, name)` unique, `application_runs (workspace_id, queued_at)`, active-per-cluster filtered unique, `application_run_logs (workspace_id, run_id, seq_from)` unique).

### Task 8: Clusters feature (from server, SSH tunnel, test)

**Files:**
- Create: `Application/Abstractions/IClusterConnector.cs`; `Application/Features/Clusters/{IClusterService.cs, ClusterErrors.cs, ClusterMappings.cs, Validators/}`; `Contracts/Clusters/ClusterContracts.cs`
- Create: `Infra/Kubernetes/SshTunnelClusterConnector.cs`; `Infra/Services/Clusters/ClusterService.cs`; `Api/Endpoints/ClusterEndpoints.cs`
- Modify: `Infra/Services/Servers/ServerService.cs` (delete → 409 `SERVER_IN_CLUSTER`), `ServerErrors.cs`
- Test: `IntegrationTests/FeatureTests/ClusterTest/ClusterTests.cs`, `Infrastructure/Fakes/FakeClusterConnector.cs`

**Interfaces:**
- Produces: `interface IClusterConnector { Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct); }` (throws `ClusterConnectException(ClusterFailure, message)`; `ClusterFailure { ServerUnreachable, KubeconfigUnreadable, ApiUnreachable }`); `IClusterService.ListAsync / GetAsync / CreateFromServerAsync(ws, CreateClusterFromServerRequest(Guid ServerId, string Name)) / TestAsync(ws, id) / DeleteAsync`; responses `ClusterResponse(Id, Name, KubeVersion, NodeCount, Status, StatusReason, LastCheckedAt, Nodes[])`; error codes `CLUSTER_NOT_FOUND`, `CLUSTER_NAME_TAKEN`, `CLUSTER_SERVER_NOT_READY`, `CLUSTER_SERVER_NOT_K3S`, `CLUSTER_SERVER_IN_USE`, `CLUSTER_UNREACHABLE` (502), `CLUSTER_KUBECONFIG_UNREADABLE` (502, message suggests passwordless sudo), `CLUSTER_HAS_APPLICATIONS` (409), `SERVER_IN_CLUSTER` (409).
- [ ] Steps: failing tests (`CreateFromServer_K3sServer_CreatesSingleNodeCluster`, `CreateFromServer_NoK3s_IsBadRequest`, `CreateFromServer_ServerAlreadyInCluster_IsConflict`, `Test_Reachable_UpdatesVersionAndNodes`, `Test_SudoFails_IsKubeconfigUnreadable`, `Delete_WithApps_IsConflict`, `ServerDelete_InCluster_IsConflict`, other workspace → 404) → implement connector (SSH pinned → `sudo -n cat /etc/rancher/k3s/k3s.yaml` with `RunAsync`, exit ≠ 0 → `KubeconfigUnreadable`; `ForwardLocalAsync("127.0.0.1", 6443)`; `ClusterSession.FromKubeconfig(yaml, new Uri($"https://127.0.0.1:{port}"))`; session dispose closes forward and shell) → PASS; `docs/api/clusters.md`.

### Task 9: Applications feature (CRUD, list, delete rules)

**Files:**
- Create: `Application/Features/Apps/{IAppService.cs, AppErrors.cs, AppMappings.cs, Validators/AppValidators.cs}`; `Contracts/Apps/AppContracts.cs`; `Infra/Services/Apps/AppService.cs`; `Api/Endpoints/AppEndpoints.cs`
- Test: `IntegrationTests/FeatureTests/AppTest/AppTests.cs`

**Interfaces:**
- Produces: `CreateAppRequest(Guid ClusterId, string Name, string Namespace, string SourceType, string? RepoUrl, string? Chart, string? Version, string? ValuesYaml, string? Yaml, bool AdoptExisting, bool OverwriteSecrets, int? TimeoutSeconds)`; `UpdateAppRequest` (same minus cluster/name/namespace); `AppResponse(..., Revision, LastRun)`; list query `page,pageSize,search,clusterId,sortBy,sortDesc` → `PagedResponse<AppResponse>`; `DELETE /applications/{id}?forget=true`; codes `APP_NOT_FOUND`, `APP_NAME_TAKEN`, `APP_INVALID` (validation details), `APP_NOT_UNINSTALLED` (409 on delete without forget after an apply).
- [ ] Steps: failing tests (create per source type with validation: chart sources need version; yaml source needs yaml and parses with `ManifestParser`; values must be valid YAML mapping; name/namespace rules; duplicate name in cluster+namespace → 409; list paging/filter by cluster/sort; delete never-applied ok; delete after apply → 409 unless `forget=true`; other workspace 404) → implement → PASS; `docs/api/applications.md`.

### Task 10: Application runs (start, worker, execution, logs, cancel)

**Files:**
- Create: `Infra/Services/Runs/RunLogChunker.cs` (extract the chunk/flush logic from `RunReporter`; `RunReporter` uses it — provisioning tests must stay green)
- Create: `Application/Features/Apps/{IAppRunService.cs, IAppRunExecutionService.cs}`; `Contracts/Apps/AppRunContracts.cs`; `Infra/Services/Apps/{AppRunService.cs, AppRunExecutionService.cs, AppRunReporter.cs}`; `Api/Workers/AppRunWorker.cs`; `Api/Endpoints/AppRunEndpoints.cs`
- Modify: `Api/Hubs/RunsHub.cs` (`SubscribeApp(workspaceId, runId, afterSeq)`; events reuse names with an app-run payload: `AppRunLog`, `AppRunStep`, `AppRunStatus`), `IRunEvents` gains app-run methods, `Infra/Services/Runs/RunService.cs` (start → 409 when a cluster containing the server has an active app run), DI registrations (`HelmOptions` bound from `Kubernetes`, `IManifestRenderer`, `IManifestApplier`, `IClusterConnector`)
- Test: `IntegrationTests/FeatureTests/AppTest/AppRunTests.cs`, `AppRunsHubTests.cs`; fakes `FakeManifestRenderer`, stub API via `FakeClusterConnector` (returns `ClusterSession` over `StubKubernetesApi`)

**Interfaces:**
- Produces: `POST /applications/{id}/runs {mode: plan|apply|uninstall, fromRunId?}` → `AppRunResponse`; `GET /application-runs` (paged), `GET /application-runs/{id}` → `AppRunDetailResponse(Run, Steps, Objects: ObjectResult[], Snapshot)`, `/logs?afterSeq=`, `POST /{id}/cancel`; codes `APP_CLUSTER_BUSY` (409, names active run), `APP_SERVER_BUSY` (409, provisioning run on a node), `APP_RUN_NOT_FOUND`, `APP_RUN_NOT_CANCELLABLE`, `APP_NOTHING_TO_UNINSTALL` (400, empty inventory). Steps per spec: Connect, Render, Plan, Apply, Wait, Prune (uninstall: Connect, Delete, Wait).
- [ ] Steps: failing tests
  - `Run_Plan_RecordsObjectsAndAppliesNothing`; `Run_Apply_CreatesObjects_IncrementsRevision_SavesInventory`;
    `Run_ApplyTwice_SecondIsUnchanged`; `Run_RenderFails_NothingApplied`; `Run_Conflict_FailsWithoutAdopt`;
    `Run_FailsMidApply_InventoryKeepsAppliedObjects`; `Run_Uninstall_DeletesInventory_KeepsNamespace`;
    `Run_FromRunId_UsesThatSnapshot`; `Run_EditWhileQueued_UsesSnapshot`;
    `Start_SecondOnSameCluster_IsClusterBusy`; `Start_ProvisioningActiveOnNode_IsServerBusy`;
    `ProvisioningStart_AppRunActiveOnCluster_IsBusy`; `Cancel_Running_EndsCancelled`;
    `Logs_NeverContainValues` (values contain `s3cr3t-value`; no log line/step message contains it);
    hub: `SubscribeApp_ReceivesEveryLineOnce_AndFinalStatus`.
  → implement (worker = copy of `RunWorker` structure for app runs: recover, sweep, claim, lease renew, scope per run) → PASS full suite.

### Task 11: Frontend — clusters (real), Applications, run page

**Files:**
- Modify: `frontend/src/lib/env.ts` (`MOCKED_RESOURCES` drops `clusters`; keep `kube` only for the resource pages until removed), delete `mocks/services/cluster-service.ts` usage for clusters; `routes/_app/clusters/index.tsx` (standard list: name, version, nodes, status, apps count; "Add from server" dialog listing ready servers with k3s; Test action; delete with type-to-confirm), `routes/_app/clusters/$clusterId/index.tsx` (overview: version, node list, applications of the cluster), resource pages show "Coming with cluster resources" for real clusters
- Create: `routes/_app/applications/index.tsx` (standard list page, filter cluster, sort name/updated), `routes/_app/applications/new.tsx` and `$appId.tsx` (form: cluster, name, namespace, source type, repo/chart/version or YAML editor, values CodeMirror with "no secrets" note, flags; Plan / Apply / Uninstall / Forget; run history), `routes/_app/application-runs/$runId.tsx` (steps + live log via `useRunLog` extended with a run kind + objects table with action badges create/update/unchanged/conflict/prune/kept); `services/api/{cluster,app}-service.ts`, `hooks/api/{use-cluster,use-app}.ts`; nav: "Applications" under Infrastructure after Clusters
- Run: `pnpm gen:api` against a temporary Api on port 5055 (stop it by PID only)
- [ ] Steps: implement → `pnpm lint && pnpm typecheck && pnpm build && pnpm exec prettier --check "src/**/*.{ts,tsx,css}"` — Expected: all clean. (No frontend test runner; note in report.)

### Task 12: Docs, Docker image, rules

**Files:**
- Create: `docs/kubernetes.md` (model, terminology table, connection, render, plan/apply/prune/hooks/health, generated secrets, locks, delete rules, limits)
- Modify: `docs/ui.md` (Applications, clusters real), `docs/roadmap.md` §4 (Kubernetes target: step 1–3 done; next: cluster resources, kubeconfig paste, Git charts, vault, releases), `deploy/` Dockerfile (pinned helm v4.3.1 with sha256 check), `AGENTS.md` (layout, dependency rule, decisions row), `.claude/rules/kubernetes.md`, `.claude/rules/jobs.md` (application runs section)
- [ ] Steps: write docs → `~/.dotnet/dotnet test --solution TimeOps.slnx` (all green, SQLite) → convention-reviewer subagent → fix findings → final whole-branch review.
