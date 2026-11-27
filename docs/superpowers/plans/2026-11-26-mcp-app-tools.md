# MCP application tools Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Four MCP tools (`list_applications`, `get_application_status`, `list_pods`, `get_pod_logs`) so an agent can diagnose an
application; the token dialog ticks the Logs scope by default.

**Architecture:** Tools in `TimeOps.Mcp/Tools/` call existing Application services (`IAppService`,
`IAppResourceService`, `IAppRunService`, `IPodLogService`). `McpCaller.RequireWorkspaceAsync` checks scope + workspace
once; `AppLookup` resolves an application by name or id. Tests run the MCP SDK client against the Api with the stub
Kubernetes API.

**Tech Stack:** .NET 10, ModelContextProtocol.AspNetCore 2.4.0, xunit v3; React (one default change).

**Spec:** `docs/superpowers/specs/2026-11-26-mcp-app-tools-design.md`

## Global Constraints

- **Agents never commit.** `TimeOps.Mcp` references only Application and Contracts.
- No magic strings: tool names, argument limits and messages are constants on the tool classes.
- Scopes: `list_applications`, `get_application_status`, `list_pods` → `mcp:read`; `get_pod_logs` → `mcp:logs`.
- `get_pod_logs` requires `pod` (Kubernetes name); never picks a pod by itself.
- Limits: list ≤ 100 (`Paging.MaxPageSize`); `tailLines` default **200**, 1–**1000**; `sinceMinutes` 1–**43200**;
  log output ≤ **64 KiB**, keeping the end, first line `[earlier output cut: showing the last 64 KiB]`.
- Workspace not allowed ⇒ same message as unknown: `Workspace '<slug>' was not found or this access token may not use it.`
- Never return secret values; log text is never written to TimeOps logs.
- Tests on SQLite and Postgres.

## Review Focus

1. **Ambiguous application name** (same name on two clusters): error lists both with id, cluster, namespace; a retry
   with the id works → Task 1 test.
2. **A pod name from another application or a system pod**: refused, message lists the application's pods → Task 2 test.
3. **Cluster unreachable**: `get_application_status` and `get_pod_logs` return a tool error with the service's message,
   not an exception / 500 → Task 1 and Task 2 tests (`ClusterApiFactory.UnreachableApiPrefix`).
4. **Huge log**: output stays ≤ 64 KiB + the cut line, ends with the last log line → Task 2 test.
5. **Token without `mcp:logs`** calling `get_pod_logs`: tool error naming the scope; `mcp:read` tools still work → Task 2 test.

---

### Task 1: Workspace check, application lookup, `list_applications`, `get_application_status`

**Files:**
- Modify: `backend/Src/TimeOps.Mcp/McpCaller.cs` (inject `IWorkspaceService`)
- Create: `backend/Src/TimeOps.Mcp/Tools/AppLookup.cs`, `backend/Src/TimeOps.Mcp/Tools/ApplicationTools.cs`
- Modify: `backend/Tests/TimeOps.IntegrationTests/Infrastructure/ClusterApiFactory.cs` (`sealed` → not sealed, so an MCP subclass can enable `Mcp`)
- Create: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/McpTest/McpApplicationToolTests.cs` (+ `McpClusterApiFactory : ClusterApiFactory` setting `Mcp:Enabled=true`, shared MCP client helpers moved to `McpTest/McpClients.cs` if both test classes need them)

**Interfaces:**
- `McpCaller.RequireWorkspaceAsync(string slug, string scope, CancellationToken ct) → Task<Guid>`; `list_workspaces` keeps its own filter.
- `AppLookup` (static): `FindAsync(IAppService apps, Guid workspaceId, string application, CancellationToken ct) → Task<AppResponse>`; throws `McpException` with `NotFoundMessage` / `AmbiguousMessage(matches)`.
- Records (in `ApplicationTools.cs`): `McpApplication(Guid Id, string Name, string? Cluster, string Namespace, string? Environment, string? Chart, string? Version, int Revision, DateTime? LastAppliedAt)`, `McpApplicationList(IReadOnlyList<McpApplication> Items, int Total)`, `McpObjectStatus(string Kind, string? Namespace, string Name, bool Managed, string Health, string? Message, string? Ready, string? Status, int? Restarts, IReadOnlyList<string> Images)`, `McpLastRun(string Mode, string Status, DateTime? FinishedAt, string? ErrorMessage)`, `McpApplicationStatus(McpApplication Application, string Health, bool Truncated, McpLastRun? LastRun, IReadOnlyList<McpObjectStatus> Objects)`.
- Tool names: `list_applications(workspace, search?)`, `get_application_status(workspace, application)`.

- [ ] **Step 1: Failing tests** (`McpApplicationToolTests`, `IClassFixture<McpClusterApiFactory>`; apply an app as `AppResourceTests.AppliedAsync` does, seed a crashing pod in its tree with `CrashLoopBackOff` and restarts 5; token with `mcp:read` + `mcp:logs` for that workspace):
  - `ListApplications_ReturnsTheWorkspacesApps` (name, cluster, namespace, total).
  - `ListApplications_OtherWorkspace_IsToolError` (token selecting workspace A, slug of B → message above).
  - `GetStatus_ByName_ReturnsHealthObjectsAndLastRun`: health `degraded`, the pod object with status `CrashLoopBackOff`, restarts 5; last run `apply` / `succeeded`.
  - `GetStatus_AmbiguousName_ListsMatches_ThenIdWorks` (same name in two namespaces).
  - `GetStatus_UnknownApplication_IsToolError`.
  - `GetStatus_UnreachableCluster_IsToolError` (imported cluster at `https://unreachable…`).
  - `GetStatus_NeverReturnsSecretValues`: the JSON text does not contain the app's secret value.
- [ ] **Step 2: Run, see them fail** — `cd backend && ~/.dotnet/dotnet test --project Tests/TimeOps.IntegrationTests -- --filter-class "*McpApplicationToolTests"`.
- [ ] **Step 3: Implement** `RequireWorkspaceAsync`, `AppLookup`, the two tools (service failures → `McpException` with the `AppError` messages).
- [ ] **Step 4: Pass** on SQLite and Postgres; `McpTests` still green.

---

### Task 2: `list_pods` and `get_pod_logs`

**Files:**
- Create: `backend/Src/TimeOps.Mcp/Tools/PodTools.cs`
- Test: add to `McpApplicationToolTests.cs`

**Interfaces:** `list_pods(workspace, application)` → `IReadOnlyList<McpPod>` with `McpPod(string Name, string? Status, string? Ready, int? Restarts, string Health, DateTime? CreatedAt, IReadOnlyList<string> Containers)` (containers from the pod object's `spec.containers` names; if the tree node lacks them, the images list is shown and `Containers` is empty — see Step 3). `get_pod_logs(workspace, application, pod, container?, tailLines = 200, sinceMinutes?, previous = false)` → string. Constants `DefaultTailLines = 200`, `MaxTailLines = 1000`, `MaxSinceMinutes = 43200`, `MaxOutputBytes = 64 * 1024`, `CutLine`.

- [ ] **Step 1: Failing tests** (stub `GET /api/v1/namespaces/{ns}/pods/{pod}/log` as `ClusterResourceTests.Logs_ReturnsTail_NeverLogged`):
  - `ListPods_ReturnsTheApplicationsPods` (name, status, restarts, containers; no pods of another app).
  - `PodLogs_ReturnsTail_WithPreviousAndContainer` (request query has `tailLines=50`, `previous=true`, `container=web`; text returned; text not in `api.Logs.Entries`).
  - `PodLogs_PodNotInApplication_IsToolError_ListingPods`.
  - `PodLogs_WithoutLogsScope_IsToolError_ReadToolsStillWork`.
  - `PodLogs_TailOutOfRange_IsToolError` (0 and 1001).
  - `PodLogs_HugeOutput_IsCutTo64KiB_KeepingTheEnd`.
  - `PodLogs_UnreachableCluster_IsToolError`.
- [ ] **Step 2: Run, see them fail.**
- [ ] **Step 3: Implement**: scope → workspace → app → tree (`GetTreeAsync`) → pod must be a `Pod` node → `IPodLogService.ReadAsync(ws, app.ClusterId, app.Namespace, pod, new PodLogRequest(container, tailLines, sinceMinutes * 60, previous, Timestamps: true))` → cut. (Check `PodLogRequest` has `Previous`; it does.)
- [ ] **Step 4: Pass** on SQLite and Postgres; full suite on SQLite.

---

### Task 3: Instructions, Logs ticked by default, docs

**Files:**
- Modify: `backend/Src/TimeOps.Mcp/McpSetup.cs` (`ServerInstructions`: the four tools; the loop list_workspaces → list_applications → get_application_status / list_pods → get_pod_logs, `previous=true` for crash loops; with several pods, list them and ask the user which one before reading logs)
- Modify: `frontend/src/components/api-tokens/create-api-token-dialog.tsx` (default scopes `[API_TOKEN_SCOPE_READ, API_TOKEN_SCOPE_LOGS]`)
- Modify: `docs/mcp.md` (tools table), `docs/user-guide/access-tokens.md` (Logs ticked by default, what agents can do now), `docs/roadmap.md` MCP row

- [ ] **Step 1:** `Connect_ReturnsServerInstructions` additionally asserts the four tool names appear in the instructions (fails first).
- [ ] **Step 2:** Implement; run `McpTests`; `cd frontend && pnpm lint && pnpm typecheck && pnpm build`.
- [ ] **Step 3:** Docs; `convention-reviewer`; leave uncommitted.


---

## Part 2: renames and cluster tools (2026-11-26)

Spec section "Cluster tools". Same constraints as above; cluster tools are read-only; `TimeOps.Mcp` references only
Application and Contracts.

### Task 4: Rename application pod tools

- `list_pods` → `list_application_pods`, `get_pod_logs` → `get_application_pod_logs`; `PodTools` → `ApplicationPodTools`
  (constants `ListApplicationPodsName`, `GetApplicationPodLogsName`); tests and docs follow.
- `AppLookup.NotFoundMessage` adds: "For workloads not deployed by TimeOps use list_cluster_resources (kind pods) with search."
- [ ] Update tests first (names), see them fail to compile; rename; `McpApplicationToolTests`, `McpTests` green.

### Task 5: Cluster tools

**Files:** `TimeOps.Mcp/Tools/ClusterLookup.cs`, `TimeOps.Mcp/Tools/ClusterKinds.cs`, `TimeOps.Mcp/Tools/ClusterTools.cs`;
test `McpTest/McpClusterToolTests.cs` (fixture `McpApplicationToolTests.McpClusterApiFactory`).

**Interfaces:**
- `ClusterLookup.FindAsync(IClusterService clusters, Guid workspaceId, string cluster, CancellationToken ct) → Task<ClusterResponse>` (id or name, case-insensitive; `NotFoundMessage(cluster)`).
- `ClusterKinds`: slug constants + `IReadOnlyList<string> All`; `ListAsync(IClusterResourceService, ws, clusterId, kind, ns, ct) → Task<IReadOnlyList<object>>` switching on the slug to `ListAsync<TSummary>`; unknown kind → `UnknownKindMessage(kind)` listing `All`.
- Tools: `list_clusters(workspace)` → `[{ id, name, status, statusReason, kubeVersion, nodeCount, applicationCount, source }]`;
  `list_cluster_resources(workspace, cluster, kind, namespace?, search?)` → `{ kind, total, truncated, items }` (≤ 200);
  `get_cluster_resource(workspace, cluster, kind, namespace?, name)` → the detail without the last-applied annotation;
  `list_cluster_events(workspace, cluster, namespace?, object?)` → ≤ 200 newest first;
  `get_cluster_pod_logs(workspace, cluster, namespace, pod, container?, tailLines = 200, sinceMinutes?, previous)` → text ≤ 64 KiB (shared `LogLimits` with the application tool).

- [ ] **Failing tests:** `ListClusters_ReturnsTheWorkspacesClusters`; `ListResources_Pods_AllNamespaces_IncludesNonApplicationPods` (seed a pod in `kube-system` not owned by any application); `ListResources_SearchAndNamespace_Filter`; `ListResources_UnknownKind_IsToolErrorListingKinds`; `ListResources_EveryKind_IsAccepted` (each `ClusterKinds.All` returns no error on the stub); `GetResource_Secret_KeysOnly_NoValuesNoLastApplied`; `ListEvents_FilterByObject`; `ClusterPodLogs_AnyPod` (request path/namespace/container); `ClusterPodLogs_WithoutLogsScope_IsToolError`; `UnknownCluster_IsToolError`; `ClusterOfAnotherWorkspace_IsNotFound`.
- [ ] Implement; pass on SQLite and Postgres.

### Task 6: Instructions and docs

- `ServerInstructions`: the two groups and the decision rule (spec "Choosing tools"); test asserts every tool name appears.
- `docs/mcp.md` tools table (two groups), `docs/user-guide/access-tokens.md` (what agents can read), roadmap row.
- Full suite on SQLite; final review.
