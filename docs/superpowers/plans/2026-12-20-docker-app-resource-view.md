# Docker Application Overview and Resource View Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a default **Overview** tab to the Docker application page: summary cards and a service → container tree,
built from a richer stored snapshot, plus live CPU and memory per container behind a 15 s cache.

**Architecture:** The engine gains a stats call on `DockerApiSession`. Refresh and runs keep their `compose ps` and add a
best-effort inspect of each container. The details go into the existing `containers_json` snapshot, which sheds details
before it drops containers. A new small service, `IDockerAppStatsService`, reads the containers from the snapshot. It
asks `IDockerContainerService.GetStatsAsync`, which caches each container's stats for 15 s in an `IMemoryCache`. The
frontend builds the tree from the snapshot with a pure `lib/docker-app-tree.ts` and polls stats while Overview is visible.

**Tech Stack:** .NET 10, FluentResults, xUnit v3 (engine, unit, integration tests), React + TanStack Query + Vitest.

**Spec:** `docs/superpowers/specs/2026-12-20-docker-app-resource-view-design.md` (approved 2026-12-20).

## Global Constraints

- `TimeOps.Docker` references no TimeOps project and no NuGet package; Docker API only over `dial-stdio` (`DockerApiSession`).
- Containers only as a validated `ContainerRef` in the URL path; never read a container's env, command, entrypoint,
  arguments or health-check log.
- No schema migration: everything new lives in the existing `ContainersJson` columns (limit
  `DockerApp.ContainersJsonMaxLength` = 32,000, same for `DockerAppRun`).
- Over the limit: drop the new details first (mounts, ids, times, restart count, exit code). Every container keeps
  service, name, image, state, health, status, ports and networks. Drop containers only if it still does not fit.
- Stats cache TTL **15 s**, keyed by `(hostId, container id)`, falling back to the container name. The frontend polls
  every **15 s**, only while Overview is visible.
- The stats endpoint reads containers from the snapshot, never from the request, and requires `RequireMember()`.
- Overview is the first tab and the default (no `?tab=` → Overview). **Containers stays unchanged.** Overview rows have
  no start / stop / restart; Logs and Shell only link to the existing tabs.
- `DockerAppHealth` classification does not change.
- No magic strings (constants), UTC `DateTime`, English only.
- **Agents never commit**: every "Leave uncommitted" step means stop with the change in the working tree.
- Tests first: each test must fail before its code exists. Break the code on purpose once to see it fail.

## Review Focus

1. **Snapshots stored before this change** (no id, restart count or mounts): Overview renders them with "—" and stats
   fall back to the container name. Pinned in Task 2 (`ReadContainers_OldRecord_HasNullDetails`) and Task 4
   (`buildTree` with an old record).
2. **A container removed between `compose ps` and inspect** (inspect answers 404): the snapshot keeps it without details,
   and Refresh succeeds. Pinned in Task 2 (`Refresh_InspectMissingContainer_KeepsItWithoutDetails`).
3. **A scaled service** (two containers of one service): both appear under one service node, "2/2 running". Pinned in
   Task 4.
4. **Stopped containers**: never sent to the stats call; the tree shows exit code and "finished … ago". Pinned in
   Task 3 (`Stats_SkipsStoppedContainers`) and Task 4.
5. **Host unreachable for stats**: 502, and the tree from the snapshot stays visible with "stats unavailable". Pinned in
   Task 3 (`Stats_HostUnreachable_Returns502`) and Task 4 (overview component test).

---

### Task 1: Engine: container stats over the Docker API

**Files:**
- Create: `backend/Src/TimeOps.Docker/DockerClient.Stats.cs` (partial `DockerApiSession`)
- Modify: `backend/Src/TimeOps.Docker/DockerModels.cs` (add `ContainerStats`)
- Test: `backend/Tests/TimeOps.Docker.Tests/DockerApiSessionStatsTests.cs` (same `ScriptedStream` / `Answer` pattern as
  `DockerApiSessionNetworkTests`)

**Interfaces:**
- Produces: `public sealed record ContainerStats(double CpuPercent, long MemoryUsedBytes, long? MemoryLimitBytes, DateTime ReadAt);`
- Produces: `public Task<ContainerStats?> ContainerStatsAsync(string container, CancellationToken ct)` on `DockerApiSession`.
  It sends `GET /containers/{ContainerRef, URL-encoded}/stats?stream=false`. It returns null on 404 and throws
  `ArgumentException` for an invalid name (validate the name with `ContainerRef`, as the other container calls do).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task ContainerStats_ComputesCpuLikeDockerStats()
// body: cpu_stats.cpu_usage.total_usage=400_000_000, precpu=200_000_000,
//       system_cpu_usage=12_000_000_000, precpu system=10_000_000_000, online_cpus=4
// → CpuPercent == 40.0 (cpuDelta/systemDelta*online*100); ReadAt == the body's "read" as UTC
[Fact] public async Task ContainerStats_MemoryUsedSubtractsInactiveFile()
// memory_stats.usage=300 MiB, stats.inactive_file=100 MiB (cgroup v2), limit=1 GiB
// → MemoryUsedBytes == 200 MiB, MemoryLimitBytes == 1 GiB
[Fact] public async Task ContainerStats_CgroupV1_UsesTotalInactiveFile()
[Fact] public async Task ContainerStats_NoPreviousSample_CpuIsZero()   // precpu system_cpu_usage missing/0 → 0.0
[Fact] public async Task ContainerStats_MissingContainer_ReturnsNull() // 404
[Fact] public async Task ContainerStats_SendsEncodedPathWithStreamFalse()
// request line == "GET /v1.41/containers/shop-db-1/stats?stream=false HTTP/1.1" (follow the existing version prefix)
[Fact] public async Task ContainerStats_InvalidName_Throws()           // "../x" → ArgumentException, nothing written
```

- [ ] **Step 2: Run them and confirm they fail**

Run: `cd backend && dotnet test --project Tests/TimeOps.Docker.Tests --filter-class "*DockerApiSessionStatsTests"`
Expected: does not compile (`ContainerStatsAsync` missing).

- [ ] **Step 3: Implement `ContainerStats` and `ContainerStatsAsync`**

CPU: `cpuDelta = total_usage − precpu total_usage`, `systemDelta = system_cpu_usage − precpu system_cpu_usage`,
`online = online_cpus`, else the count of `percpu_usage`, else 1. Result:
`cpuDelta > 0 && systemDelta > 0 ? cpuDelta / systemDelta * online * 100 : 0`.

Memory: `usage − (stats.inactive_file ?? stats.total_inactive_file ?? 0)`, never below 0. A limit that is 0 or missing
gives null. Read the body into private records (System.Text.Json source-generated, as the existing session does) that
declare only these fields.

- [ ] **Step 4: Run the tests and confirm they pass**

Same command. Expected: all pass. Comment out the inactive-file subtraction, watch the memory test fail, then restore it.

- [ ] **Step 5: Leave uncommitted**

---

### Task 2: Richer snapshot on Refresh and runs (details shed first)

**Files:**
- Modify: `backend/Src/TimeOps.Contracts/Docker/DockerContracts.cs:107` (`DockerContainerResponse`)
- Modify: `backend/Src/TimeOps.Application/Features/Docker/DockerMappings.cs:118-138` (`ReadContainers`, `WriteContainers`)
- Create: `backend/Src/TimeOps.Infra/Docker/DockerContainerDetailsReader.cs`
- Modify: `backend/Src/TimeOps.Infra/Services/Docker/DockerAppService.cs:264-269` (RefreshAsync)
- Modify: `backend/Src/TimeOps.Infra/Services/Docker/DockerAppRunExecutionService.cs` (`Outcome`, the Status step at
  ~line 321, `TryPsAsync` callers, `Record` at ~line 168)
- Test: `backend/Tests/TimeOps.UnitTests/…/DockerMappingsContainersTests.cs` (put it next to the existing Application tests)
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/DockerTest/DockerSnapshotTests.cs`
- Modify (fake): `backend/Tests/TimeOps.IntegrationTests/Infrastructure/Fakes/FakeDockerApi.cs`. The inspect route already
  exists at ~line 514. Add a way to make it answer 404 or fail for one container.
- Docs: `.claude/rules/docker.md` (snapshot fields and the size rule), `docs/database.md` (the `containers_json`
  description), `docs/api/docker.md` (new container fields)

**Interfaces:**
- Produces (contract, new optional trailing parameters so old JSON and old call sites still work):
  ```csharp
  public sealed record DockerContainerResponse(string Service, string Name, string Image, string State, string Health, string Status,
      IReadOnlyList<DockerPortResponse> Ports, IReadOnlyList<string>? Networks = null,
      string? Id = null, string? ImageId = null, int? RestartCount = null, int? ExitCode = null,
      DateTime? StartedAt = null, DateTime? FinishedAt = null, IReadOnlyList<DockerContainerMountResponse>? Mounts = null);
  ```
  (`DockerContainerMountResponse` already exists in `DockerHostObjectContracts.cs:48`.)
- Produces: `public static string WriteContainers(IReadOnlyList<ContainerInfo> containers, IReadOnlyDictionary<string, ContainerDetails>? details = null)`,
  where `details` is keyed by container name.
- Produces: `internal static class DockerContainerDetailsReader { public static Task<IReadOnlyDictionary<string, ContainerDetails>> ReadAsync(DockerClient client, IReadOnlyList<ContainerInfo> containers, ILogger logger, CancellationToken ct); }`.
  It opens one `OpenApiSessionAsync` and inspects each container in turn. A 404 leaves that container out. Any
  `DockerCommandException`, `IOException` or `TimeoutException` returns what was read so far and logs a warning (never
  rethrows). Cancellation still propagates.

- [ ] **Step 1: Write the failing unit tests (mappings)**

```csharp
[Fact] void WriteContainers_WithDetails_StoresThem()
// round trip through ReadContainers: Id, ImageId, RestartCount=3, ExitCode=null, StartedAt (UTC), Mounts[0].Name == "shop_data"
[Fact] void WriteContainers_TooLong_DropsDetailsBeforeContainers()
// 60 containers with long mounts so the full JSON is > 32_000 but the plain JSON fits:
// all 60 kept, every Mounts/Id/RestartCount == null, Ports and Networks kept
[Fact] void WriteContainers_TooLongEvenWithoutDetails_DropsContainersFromTheEnd()
// result length <= DockerApp.ContainersJsonMaxLength, first container kept, details null
[Fact] void ReadContainers_OldRecord_HasNullDetails()
// JSON stored before this change (only the old 8 fields) → Id/RestartCount/Mounts null, no exception
```

- [ ] **Step 2: Run them and confirm they fail**

Run: `cd backend && dotnet test --project Tests/TimeOps.UnitTests --filter-class "*DockerMappingsContainersTests"`
Expected: does not compile (no `details` parameter).

- [ ] **Step 3: Extend the contract and `WriteContainers`**

Three passes: with details, then without details, then the existing drop-from-the-end loop.

- [ ] **Step 4: Run the unit tests and confirm they pass**

- [ ] **Step 5: Write the failing integration tests**

```csharp
[Fact] async Task Refresh_StoresInspectDetails()
// fake daemon container restarted 2 times, a named volume mount → GET app: containers[0].restartCount == 2, mounts[0].name set, id set
[Fact] async Task Refresh_InspectMissingContainer_KeepsItWithoutDetails()
// inspect answers 404 for one of two containers → 200, both containers listed, the missing one has restartCount null
[Fact] async Task Refresh_InspectFails_StillSucceedsWithComposePsData()
// Docker API stream fails → 200, containers from compose ps, health recorded as before
[Fact] async Task ApplyRun_RecordsDetailsInAppAndRun()
// after a successful apply run: app and run containers carry restartCount / id
```

- [ ] **Step 6: Run them and confirm they fail**

Run: `cd backend && dotnet test --project Tests/TimeOps.IntegrationTests --filter-class "*DockerSnapshotTests"`
Expected: FAIL (`restartCount` null).

- [ ] **Step 7: Wire `DockerContainerDetailsReader` into RefreshAsync and the run**

RefreshAsync: after `PsAsync`, call `ReadAsync(session.Client, containers, logger, ct)` and pass the result to
`WriteContainers`. Run: add `IReadOnlyDictionary<string, ContainerDetails>? Details` to `Outcome`, fill it next to every
place that sets `outcome.Containers`, and pass it in `Record`. Health stays `FromContainers(..., containers)`.

- [ ] **Step 8: Run the integration tests, then the whole Docker integration folder, and confirm they pass**

Run: `cd backend && dotnet test --project Tests/TimeOps.IntegrationTests --filter-namespace "*DockerTest*"`
Expected: all pass (existing tests unchanged).

- [ ] **Step 9: Update the docs listed under Files**

- [ ] **Step 10: Leave uncommitted**

---

### Task 3: Stats service, 15 s cache and endpoint

**Files:**
- Modify: `backend/Directory.Packages.props` and `backend/Src/TimeOps.Infra/TimeOps.Infra.csproj`: add
  `Microsoft.Extensions.Caching.Memory` (not ASP.NET; allowed in Infra). Call `services.AddMemoryCache()` in Infra's DI.
- Modify: `backend/Src/TimeOps.Contracts/Docker/DockerHostObjectContracts.cs` (stats records)
- Modify: `backend/Src/TimeOps.Application/Features/Docker/IDockerContainerService.cs` (`GetStatsAsync`)
- Create: `backend/Src/TimeOps.Application/Features/Docker/IDockerAppStatsService.cs`
- Create: `backend/Src/TimeOps.Infra/Docker/DockerStatsCache.cs` (singleton over `IMemoryCache`)
- Modify: `backend/Src/TimeOps.Infra/Services/Docker/DockerContainerService.cs`
- Create: `backend/Src/TimeOps.Infra/Services/Docker/DockerAppStatsService.cs` (sealed, registered by convention)
- Modify: `backend/Src/TimeOps.Api/Endpoints/DockerEndpoints.cs` (`DockerAppEndpoints`: route `Stats = ById + "/stats"`,
  operation `GetDockerAppStats`)
- Modify (fake): `FakeDockerApi.cs`: route `["containers", var name, "stats"]` returns a fixed body and counts calls per
  container. `FakeDockerDaemon`: a way to make the host unreachable, if no such switch exists yet.
- Test: `backend/Tests/TimeOps.IntegrationTests/FeatureTests/DockerTest/DockerAppStatsTests.cs`
- Docs: `docs/api/docker.md` (endpoint), `.claude/rules/docker.md` (stats through the Docker API, 15 s display cache, no
  coordination), `docs/api/permissions.md` if it lists endpoints

**Interfaces:**
- Consumes: `DockerApiSession.ContainerStatsAsync` (Task 1), and the snapshot `Id` / `State` from
  `DockerMappings.ReadContainers` (Task 2).
- Produces (contracts):
  ```csharp
  public sealed record DockerContainerStatsResponse(string Container, double CpuPercent, long MemoryUsedBytes, long? MemoryLimitBytes, DateTime ReadAt);
  public sealed record DockerAppStatsResponse(IReadOnlyList<DockerContainerStatsResponse> Containers);
  ```
- Produces: `Task<Result<IReadOnlyList<DockerContainerStatsResponse>>> GetStatsAsync(Guid workspaceId, Guid dockerHostId, IReadOnlyList<DockerContainerKey> containers, CancellationToken ct)`
  on `IDockerContainerService`, with `public sealed record DockerContainerKey(string Name, string? Id);` in Application.
  The cache key is `Id ?? Name`. Only uncached containers are read: one SSH session, at most **4** API sessions in
  parallel (a local `SemaphoreSlim` inside the call, not shared state). Unreachable → `DockerHostErrors.Unreachable`.
  A container answering 404 is left out of the result.
- Produces: `IDockerAppStatsService.GetAsync(Guid workspaceId, Guid appId, CancellationToken ct) → Task<Result<DockerAppStatsResponse>>`.
  It reads the app (`DockerAppErrors.NotFound`), takes snapshot containers whose `State == "running"` (use the existing
  constant or add one), and calls `GetStatsAsync`. No running container → empty list without touching the host.
- Produces: `GET /api/v1/workspaces/{workspaceId}/docker-apps/{appId}/stats` under `WorkspaceGroup + Group`,
  `.RequireMember()`, `Produces<ApiResponse<DockerAppStatsResponse>>`, 404, 502.

- [ ] **Step 1: Write the failing integration tests**

```csharp
[Fact] async Task Stats_ReturnsCpuAndMemoryForRunningContainers()      // values from the fake body
[Fact] async Task Stats_SkipsStoppedContainers()                       // snapshot: 1 running, 1 exited → 1 entry, fake saw 1 stats call
[Fact] async Task Stats_SecondCallWithinTtl_DoesNotReachTheHost()      // two calls → fake stats call count stays 1
[Fact] async Task Stats_OldSnapshotWithoutId_UsesName()                // snapshot JSON without id → entry keyed by name
[Fact] async Task Stats_HostUnreachable_Returns502()
[Fact] async Task Stats_UnknownApp_Returns404()
[Fact] async Task Stats_NonMember_IsRefused()                          // same expectation as the existing Refresh non-member test
[Fact] async Task Stats_OtherWorkspaceApp_Returns404()
```

- [ ] **Step 2: Run them and confirm they fail**

Run: `cd backend && dotnet test --project Tests/TimeOps.IntegrationTests --filter-class "*DockerAppStatsTests"`
Expected: 404 for the route (the endpoint does not exist).

- [ ] **Step 3: Add the package, contracts, cache, both services and the endpoint**

- [ ] **Step 4: Run the tests and confirm they pass**

Remove the cache lookup, watch `Stats_SecondCallWithinTtl_DoesNotReachTheHost` fail, then restore it.

- [ ] **Step 5: Run the full backend suite on SQLite**

Run: `cd backend && dotnet build TimeOps.slnx && dotnet test --solution TimeOps.slnx`
Expected: all pass. Postgres is not required: no schema or query change.

- [ ] **Step 6: Update the docs listed under Files**

- [ ] **Step 7: Leave uncommitted**

---

### Task 4: Frontend: Overview tab (cards and tree)

**Files:**
- Modify: `frontend/src/@types/api.gen.ts`: run `pnpm gen:api` against the running Api (Tasks 2–3 must be in place).
- Modify: `frontend/src/@types/models/docker.ts`: add `DockerAppStats = Schemas["DockerAppStatsResponse"]` and
  `DockerContainerStats`.
- Modify: `frontend/src/services/api/docker-service.ts` (`dockerAppService.getStats`)
- Modify: `frontend/src/hooks/api/use-docker.ts`: add `DOCKER_QUERY_KEYS.UseGetDockerAppStats(workspaceId, appId)` and
  `useGetDockerAppStats(workspaceId, appId, enabled)` with `refetchInterval: 15_000` and
  `refetchIntervalInBackground: false`
- Create: `frontend/src/lib/docker-app-tree.ts` and `frontend/src/lib/docker-app-tree.test.ts`
- Create: `frontend/src/components/docker/docker-app-overview.tsx` and `docker-app-overview.test.tsx`
- Modify: `frontend/src/routes/_app/docker-apps/$appId.tsx:97,127`: `TABS` starts with `"overview"`; the default tab is
  `"overview"`; render `<DockerAppOverview …/>`
- Docs: `docs/ui.md` (the Docker application page: Overview first), `docs/user-guide/docker-apps.md` (the Overview tab)

**Interfaces:**
- Consumes: `DockerApp` (`containers`, `containersAt`, `revision`, `lastAppliedAt`, `needsApply`, last run, health, as the
  header uses them today), `useGetDockerDomainList`, `useGetDockerAppStats`.
- Produces (`lib/docker-app-tree.ts`, pure):
  ```ts
  export type ServiceNode = { service: string; containers: DockerContainer[]; running: number; domains: DockerDomain[] }
  export type DockerAppTree = { services: ServiceNode[]; networks: string[]; volumes: string[] }
  export function buildTree(containers: DockerContainer[], domains: DockerDomain[]): DockerAppTree
  export function sumStats(stats: DockerContainerStats[]): { cpuPercent: number; memoryUsedBytes: number; memoryLimitBytes: number | null }
  ```
  Services and networks are sorted by name. Volumes are the distinct `mounts[].name` of type `volume`. Domains join on
  `domain.service === service`. `memoryLimitBytes` is null if any running container has no limit.

- [ ] **Step 1: Write the failing `lib` tests**

```ts
it("groups a scaled service under one node")           // 2 containers service "web" → 1 node, running 2
it("collects networks and named volumes once")         // bind mounts excluded
it("attaches domains to their service")
it("accepts records stored before details existed")    // no id/mounts/restartCount → no throw, volumes []
it("sums stats and keeps the limit null when one container has none")
```

- [ ] **Step 2: Run them and confirm they fail**

Run: `cd frontend && pnpm test src/lib/docker-app-tree.test.ts`
Expected: FAIL (module missing).

- [ ] **Step 3: Implement `buildTree` and `sumStats`**

- [ ] **Step 4: Run them and confirm they pass**

- [ ] **Step 5: Write the failing component tests**

```ts
it("shows the four cards and the tree")                // Health, Usage, Domains, Deploy; service and container names
it("shows exit code and no CPU for a stopped container")
it("shows 'stats unavailable' and keeps the tree when stats fail")
it("shows — for details missing in an old snapshot")
it("has no start, stop or restart control")            // queryByRole button name /stop|restart|start/ → null
```

- [ ] **Step 6: Run them and confirm they fail**

- [ ] **Step 7: Implement `DockerAppOverview` and the tab wiring**

Layout follows the spec sketch (decision 14). Reuse `AppStateText` / `ContainerStateText`, `formatAgo`, `ToneBadge`.
The row layout follows `AppResourceTreeView`. Logs and Shell links switch to `?tab=logs` / `?tab=exec` with that
container selected, as the Containers table's Logs button does. Refresh calls the existing refresh mutation. The stats
query is enabled only while `tab === "overview"`. Pause polling while the document is hidden.

- [ ] **Step 8: Run the frontend checks**

Run: `cd frontend && pnpm lint && pnpm typecheck && pnpm test && pnpm build`
Expected: all pass.

- [ ] **Step 9: Update the docs listed under Files**

- [ ] **Step 10: Leave uncommitted**

---

### Task 5: Verify the whole change

- [ ] **Step 1: Run the `verify-change` project skill** (backend on SQLite, frontend checks, docs check). Postgres is
  not needed: no schema or query change.
- [ ] **Step 2: Run the app** with a real Docker host, if one is available. Open a Docker application: Overview should
  be the default tab, the cards and tree should show, and CPU/RAM should update about every 15 s. Switch to Containers:
  it should look the same as before.
- [ ] **Step 3: Report the result with the test output; leave every change uncommitted.**
