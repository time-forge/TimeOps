using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Kubernetes.Tests;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

public sealed class AppRunTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);
    private static readonly string Hello = TimeOps.Provisioning.Profiles.ProfileCatalog.LoadBuiltIns().FindYaml("hello")!;

    internal static string ConfigMap(string name = "web-config", string value = "1") =>
        $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: {name} }}\ndata: {{ a: \"{value}\" }}";

    private const string Deployment = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web }
        spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx } ] } } }
        """;

    private sealed record Seeded(TestWorkspace Ws, Guid ClusterId, Guid ServerId, string ServerHost, string Ns);

    private async Task<Seeded> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var node = cluster.Nodes[0];
        return new Seeded(ws, cluster.Id, node.ServerId, node.ServerHost!, "ns-" + Guid.NewGuid().ToString("N")[..12]);
    }

    private static Task<AppResponse> YamlAppAsync(Seeded s, string yaml, string name = "web") =>
        AppTests.CreateAsync(s.Ws, new CreateAppRequest(s.ClusterId, name, s.Ns, AppSourceType.Yaml, null, null, null, null, yaml, false, false, null));

    private static Task<AppResponse> ChartAppAsync(Seeded s, string name = "web", string version = "1.0.0", string? values = null) =>
        AppTests.CreateAsync(s.Ws, new CreateAppRequest(s.ClusterId, name, s.Ns, AppSourceType.HelmRepo, "https://charts.example.com", "web",
            version, values, null, false, false, null));

    internal static Task<HttpResponseMessage> PostStartAsync(TestWorkspace ws, Guid appId, AppRunMode mode, Guid? fromRunId = null) =>
        ws.Client.PostAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{appId}{AppRunEndpoints.AppRuns}"), new StartAppRunRequest(mode, fromRunId),
            TestJson.Options, Ct);

    internal static async Task<AppRunResponse> StartAsync(TestWorkspace ws, Guid appId, AppRunMode mode, Guid? fromRunId = null) =>
        await ApiAssert.Success<AppRunResponse>(await PostStartAsync(ws, appId, mode, fromRunId));

    internal static string RunUrl(TestWorkspace ws, Guid runId) => ws.Url($"{AppRunEndpoints.Group}/{runId}");

    internal static async Task<AppRunDetailResponse> WaitForEndAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<AppRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    internal static async Task<AppRunDetailResponse> RunAsync(TestWorkspace ws, Guid appId, AppRunMode mode, Guid? fromRunId = null) =>
        await WaitForEndAsync(ws, (await StartAsync(ws, appId, mode, fromRunId)).Id);

    private static async Task<AppResponse> AppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<AppResponse>(await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{appId}"), Ct));

    private static async Task<List<RunLogLine>> LogsAsync(TestWorkspace ws, Guid runId) =>
        await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync($"{RunUrl(ws, runId)}/logs?afterSeq=0", Ct));

    private string CmPath(Seeded s, string name = "web-config") => $"/api/v1/namespaces/{s.Ns}/configmaps/{name}";

    private bool Wrote(Seeded s) => api.Kube.Writes.Any(w => w.PathAndQuery.Contains($"/namespaces/{s.Ns}", StringComparison.Ordinal));

    [Fact]
    public async Task Run_Plan_RecordsObjectsAndAppliesNothing()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap());

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(AppObjectAction.Create, done.Objects.Single(o => o.Kind == "ConfigMap").Action);
        Assert.Equal(AppObjectAction.Create, done.Objects.Single(o => o.Kind == "Namespace").Action);
        Assert.Equal(["Connect", "Render", "Plan"], done.Steps.Select(st => st.Name));
        Assert.False(Wrote(s));
        Assert.Equal(0, (await AppAsync(s.Ws, app.Id)).Revision);
    }

    [Fact]
    public async Task Run_Apply_CreatesObjects_IncrementsRevision_SavesInventory()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap());

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(1, done.Run.Revision);
        Assert.Equal(["Connect", "Render", "Plan", "Apply", "Wait for health", "Prune"], done.Steps.Select(st => st.Name));
        Assert.All(done.Steps, st => Assert.NotEqual("failed", st.Status));
        Assert.Equal(app.Id.ToString(), (string?)api.Kube.Objects[CmPath(s)]["metadata"]!["labels"]!["timeops.io/app"]);
        var after = await AppAsync(s.Ws, app.Id);
        Assert.Equal((1, 1, done.Run.Id), (after.Revision, after.InventoryCount, after.LastRunId));
    }

    [Fact]
    public async Task Run_ApplyTwice_SecondIsUnchanged()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap());
        await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        var second = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, second.Run.Status);
        Assert.Equal(AppObjectAction.Unchanged, second.Objects.Single(o => o.Kind == "ConfigMap").Action);
        Assert.Equal(2, (await AppAsync(s.Ws, app.Id)).Revision);
    }

    [Fact]
    public async Task Run_RenderFails_NothingApplied()
    {
        var s = await SeedAsync();
        var app = await ChartAppAsync(s);
        api.Renderer.FailNext("helm exited with 1: Error: chart \"web\" version \"1.0.0\" not found");

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("not found", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal("failed", done.Steps.Single(st => st.Name == "Render").Status);
        Assert.False(Wrote(s));
    }

    [Fact]
    public async Task Run_Conflict_FailsWithoutAdopt()
    {
        var s = await SeedAsync();
        api.Kube.Put(CmPath(s), ConfigMap());
        var app = await YamlAppAsync(s, ConfigMap(value: "2"));

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Equal(AppObjectAction.Conflict, done.Objects.Single(o => o.Kind == "ConfigMap").Action);
        Assert.Equal(1, done.Run.CountConflict);
        Assert.Equal("1", (string?)api.Kube.Objects[CmPath(s)]["data"]!["a"]);
    }

    [Fact]
    public async Task Run_FailsMidApply_InventoryKeepsAppliedObjects()
    {
        var s = await SeedAsync();
        api.Kube.On("PATCH", $"/apis/apps/v1/namespaces/{s.Ns}/deployments/web", HttpStatusCode.UnprocessableEntity,
            """{"kind":"Status","reason":"Invalid","message":"Deployment.apps \"web\" is invalid: spec.selector: Required value"}""");
        var app = await YamlAppAsync(s, ConfigMap() + "\n---\n" + Deployment);

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("spec.selector", done.Run.ErrorMessage, StringComparison.Ordinal);
        var after = await AppAsync(s.Ws, app.Id);
        Assert.Equal((0, 1), (after.Revision, after.InventoryCount));
    }

    [Fact]
    public async Task Run_Uninstall_DeletesInventory_KeepsNamespace()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap());
        await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Uninstall);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(["Connect", "Delete", "Wait for deletion"], done.Steps.Select(st => st.Name));
        Assert.False(api.Kube.Objects.ContainsKey(CmPath(s)));
        Assert.True(api.Kube.Objects.ContainsKey($"/api/v1/namespaces/{s.Ns}"));
        Assert.Equal(0, (await AppAsync(s.Ws, app.Id)).InventoryCount);
        Assert.Equal(HttpStatusCode.NoContent, (await s.Ws.Client.DeleteAsync(s.Ws.Url($"{AppEndpoints.Group}/{app.Id}"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Uninstall_NothingDeployed_IsBadRequest()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap());

        await ApiAssert.Error(await PostStartAsync(s.Ws, app.Id, AppRunMode.Uninstall), HttpStatusCode.BadRequest, AppErrors.Codes.NothingToUninstall);
    }

    [Fact]
    public async Task Run_FromRunId_UsesThatSnapshot()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap(value: "1"));
        var first = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);
        await ApiAssert.Success<AppResponse>(await s.Ws.Client.PutAsJsonAsync(s.Ws.Url($"{AppEndpoints.Group}/{app.Id}"),
            new UpdateAppRequest(AppSourceType.Yaml, null, null, null, null, ConfigMap(value: "2"), false, false, null), TestJson.Options, Ct));
        await RunAsync(s.Ws, app.Id, AppRunMode.Apply);
        Assert.Equal("2", (string?)api.Kube.Objects[CmPath(s)]["data"]!["a"]);

        var rollback = await RunAsync(s.Ws, app.Id, AppRunMode.Apply, first.Run.Id);

        Assert.Equal(RunStatus.Succeeded, rollback.Run.Status);
        Assert.Equal("1", (string?)api.Kube.Objects[CmPath(s)]["data"]!["a"]);
        Assert.Equal(ConfigMap(value: "1"), rollback.Snapshot.Yaml);
    }

    [Fact]
    public async Task Run_EditWhileQueued_UsesSnapshot()
    {
        var s = await SeedAsync();
        var app = await ChartAppAsync(s, version: "1.0.0");
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);
        var started = await StartAsync(s.Ws, app.Id, AppRunMode.Apply);
        await reached.WaitAsync(WaitLimit, Ct);
        await ApiAssert.Success<AppResponse>(await s.Ws.Client.PutAsJsonAsync(s.Ws.Url($"{AppEndpoints.Group}/{app.Id}"),
            new UpdateAppRequest(AppSourceType.HelmRepo, "https://charts.example.com", "web", "2.0.0", null, null, false, false, null), TestJson.Options, Ct));
        release.SetResult();

        var done = await WaitForEndAsync(s.Ws, started.Id);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal("1.0.0", (string?)api.Kube.Objects[CmPath(s, "web")]["data"]!["version"]);
    }

    [Fact]
    public async Task Start_SecondOnSameCluster_IsClusterBusy()
    {
        var s = await SeedAsync();
        var web = await ChartAppAsync(s, "web");
        var api2 = await YamlAppAsync(s, ConfigMap(), "api");
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);
        var first = await StartAsync(s.Ws, web.Id, AppRunMode.Plan);
        await reached.WaitAsync(WaitLimit, Ct);

        var error = await ApiAssert.Error(await PostStartAsync(s.Ws, api2.Id, AppRunMode.Plan), HttpStatusCode.Conflict, AppErrors.Codes.ClusterBusy);

        Assert.Contains("web", error.Message, StringComparison.Ordinal);
        release.SetResult();
        await WaitForEndAsync(s.Ws, first.Id);
    }

    [Fact]
    public async Task Start_ProvisioningActiveOnNode_IsServerBusy()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap());
        var gate = new TaskCompletionSource();
        var executing = new TaskCompletionSource();
        api.Ssh.DuringNextRun(s.ServerHost, async () =>
        {
            executing.TrySetResult();
            await gate.Task;
        });
        var provisioning = await ApiAssert.Success<RunResponse>(await s.Ws.Client.PostAsJsonAsync(s.Ws.Url($"/servers/{s.ServerId}/runs"),
            new StartRunRequest(Hello, null, false, null, "hello"), TestJson.Options, Ct));
        await executing.Task.WaitAsync(WaitLimit, Ct);

        await ApiAssert.Error(await PostStartAsync(s.Ws, app.Id, AppRunMode.Plan), HttpStatusCode.Conflict, AppErrors.Codes.ServerBusy);

        gate.SetResult();
        await ApiAssert.Success<RunDetailResponse>(await s.Ws.Client.GetAsync(s.Ws.Url($"/runs/{provisioning.Id}"), Ct));
    }

    [Fact]
    public async Task ProvisioningStart_AppRunActiveOnCluster_IsBusy()
    {
        var s = await SeedAsync();
        var app = await ChartAppAsync(s);
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);
        var run = await StartAsync(s.Ws, app.Id, AppRunMode.Plan);
        await reached.WaitAsync(WaitLimit, Ct);

        var response = await s.Ws.Client.PostAsJsonAsync(s.Ws.Url($"/servers/{s.ServerId}/runs"),
            new StartRunRequest(Hello, null, false, null, "hello"), TestJson.Options, Ct);

        await ApiAssert.Error(response, HttpStatusCode.Conflict, RunErrors.Codes.ClusterBusy);
        release.SetResult();
        await WaitForEndAsync(s.Ws, run.Id);
    }

    [Fact]
    public async Task Cancel_Running_EndsCancelled()
    {
        var s = await SeedAsync();
        var app = await ChartAppAsync(s);
        var reached = api.Renderer.HoldNext(new TaskCompletionSource().Task);
        var run = await StartAsync(s.Ws, app.Id, AppRunMode.Apply);
        await reached.WaitAsync(WaitLimit, Ct);

        await ApiAssert.Success<AppRunResponse>(await s.Ws.Client.PostAsync($"{RunUrl(s.Ws, run.Id)}/cancel", null, Ct));
        var done = await WaitForEndAsync(s.Ws, run.Id);

        Assert.Equal(RunStatus.Cancelled, done.Run.Status);
        Assert.False(Wrote(s));
    }

    [Fact]
    public async Task Logs_NeverContainValues()
    {
        const string secret = "s3cr3t-value";
        var s = await SeedAsync();
        var app = await ChartAppAsync(s, values: $"password: {secret}\nreplicaCount: 1");

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains(api.Renderer.Requests, r => r.ValuesYaml?.Contains(secret, StringComparison.Ordinal) == true);
        var logs = await LogsAsync(s.Ws, done.Run.Id);
        Assert.NotEmpty(logs);
        Assert.DoesNotContain(logs, l => l.Text.Contains(secret, StringComparison.Ordinal));
        Assert.DoesNotContain(done.Steps, st => st.Message?.Contains(secret, StringComparison.Ordinal) == true);
        Assert.DoesNotContain(done.Objects, o => o.Message?.Contains(secret, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task List_FiltersByApplication()
    {
        var s = await SeedAsync();
        var app = await YamlAppAsync(s, ConfigMap());
        var run = await RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        var page = await ApiAssert.Success<TimeOps.Contracts.Common.PagedResponse<AppRunResponse>>(
            await s.Ws.Client.GetAsync(s.Ws.Url($"{AppRunEndpoints.Group}?appId={app.Id}&mode=plan"), Ct));

        Assert.Equal([run.Run.Id], page.Items.Select(r => r.Id));
    }

    private static bool IsWrite(StubKubernetesApi.Request request) => !request.PathAndQuery.Contains("dryRun=All", StringComparison.Ordinal);

    [Fact]
    public async Task Cancel_MidApply_InventoryKeepsAppliedObjects()
    {
        var s = await SeedAsync();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new ManualResetEventSlim();
        api.Kube.On("PATCH", $"/apis/apps/v1/namespaces/{s.Ns}/deployments/web", request =>
        {
            if (IsWrite(request))
            {
                reached.TrySetResult();
                release.Wait(WaitLimit); // the stub answers under its lock: bounded wait
            }
            return (HttpStatusCode.OK, request.Body!);
        });
        var app = await YamlAppAsync(s, ConfigMap() + "\n---\n" + Deployment);
        var run = await StartAsync(s.Ws, app.Id, AppRunMode.Apply);
        await reached.Task.WaitAsync(WaitLimit, Ct);

        await ApiAssert.Success<AppRunResponse>(await s.Ws.Client.PostAsync($"{RunUrl(s.Ws, run.Id)}/cancel", null, Ct));
        release.Set();
        var done = await WaitForEndAsync(s.Ws, run.Id);

        Assert.Equal(RunStatus.Cancelled, done.Run.Status);
        var after = await AppAsync(s.Ws, app.Id);
        Assert.True(after.InventoryCount >= 1, $"inventory {after.InventoryCount}: applied objects were forgotten");
        Assert.Equal(0, after.Revision);
    }

    [Fact]
    public async Task ConnectionLost_MidApply_FailsAndKeepsAppliedObjects()
    {
        var s = await SeedAsync();
        api.Kube.On("PATCH", $"/apis/apps/v1/namespaces/{s.Ns}/deployments/web", request =>
            IsWrite(request) ? throw new HttpRequestException("connection reset") : (HttpStatusCode.OK, request.Body!));
        var app = await YamlAppAsync(s, ConfigMap() + "\n---\n" + Deployment);

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("connection", done.Run.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, (await AppAsync(s.Ws, app.Id)).InventoryCount);
    }

    [Fact]
    public async Task Apply_ConflictWithAnotherApp_NamesIt_MissingOwner_SaysHowToTakeOver()
    {
        var s = await SeedAsync();
        var other = await YamlAppAsync(s, ConfigMap("other-config"), name: "other");
        var gone = Guid.CreateVersion7();
        api.Kube.WithNamespace(s.Ns).Put(CmPath(s), $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: web-config, labels: {{ timeops.io/app: \"{other.Id}\" }} }}");
        api.Kube.Put(CmPath(s, "web-extra"), $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: web-extra, labels: {{ timeops.io/app: \"{gone}\" }} }}");
        var app = await YamlAppAsync(s, ConfigMap() + "\n---\n" + ConfigMap("web-extra"));

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("1 object belongs to application other", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("1 object carries the label of an application that no longer exists", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("without a TimeOps owner", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(done.Steps, st => st.Name == "Apply");
    }

    [Fact]
    public async Task Apply_PlanFoundConflict_WritesNothing()
    {
        var s = await SeedAsync();
        api.Kube.WithNamespace(s.Ns).Put($"/api/v1/namespaces/{s.Ns}/services/web", "apiVersion: v1\nkind: Service\nmetadata: { name: web }");
        var app = await YamlAppAsync(s, ConfigMap() + "\n---\napiVersion: v1\nkind: Service\nmetadata: { name: web }\nspec: { ports: [ { port: 80 } ] }");

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("conflict", done.Run.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1 object exists without a TimeOps owner", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("belongs to", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(done.Steps, st => st.Name == "Apply");
        Assert.False(api.Kube.Writes.Any(w => w.PathAndQuery.Contains($"/namespaces/{s.Ns}/", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Delete_DuringActiveRun_IsConflict()
    {
        var s = await SeedAsync();
        var app = await ChartAppAsync(s);
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);
        var run = await StartAsync(s.Ws, app.Id, AppRunMode.Apply);
        await reached.WaitAsync(WaitLimit, Ct);

        await ApiAssert.Error(await s.Ws.Client.DeleteAsync(s.Ws.Url($"{AppEndpoints.Group}/{app.Id}?forget=true"), Ct),
            HttpStatusCode.Conflict, AppErrors.Codes.RunActive);
        release.SetResult();
        await WaitForEndAsync(s.Ws, run.Id);
    }

    [Fact]
    public async Task Apply_TooManyObjectsToTrack_FailsBeforeWriting()
    {
        var s = await SeedAsync();
        var app = await ChartAppAsync(s);
        api.Renderer.ManyNext(4000);

        var done = await RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("too many objects", done.Run.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(Wrote(s));
        Assert.Equal(0, (await AppAsync(s.Ws, app.Id)).InventoryCount);
    }
}
