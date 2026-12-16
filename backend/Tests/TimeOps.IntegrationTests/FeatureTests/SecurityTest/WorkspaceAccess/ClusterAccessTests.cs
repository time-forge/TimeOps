using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Contracts.Environments;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.EnvironmentTest.EnvironmentRequests;
using AppRunMode = TimeOps.Contracts.Apps.AppRunMode;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;
using SecretApplyItemStatus = TimeOps.Contracts.Secrets.SecretApplyItemStatus;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;

/// <summary>
/// Kubernetes: what depends on the request or the data, so a service checks it. The role <c>user</c> has its default grants
/// (deploy, build) unless a test's own factory adds some.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ClusterAccessTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private const string Prod = "prod";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..8];

    private static Task<HttpResponseMessage> StartAsync(TestWorkspace ws, Guid appId, AppRunMode mode) =>
        ws.Client.PostAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{appId}{AppRunEndpoints.AppRuns}"), new StartAppRunRequest(mode, null, Prod),
            TestJson.Options, Ct);

    private static Task<HttpResponseMessage> CancelAsync(TestWorkspace ws, Guid runId) =>
        ws.Client.PostAsync(ws.Url($"{AppRunEndpoints.Group}/{runId}/cancel"), null, Ct);

    private static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, AppResponse app, Guid? environmentId) =>
        ws.Client.PutAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{app.Id}"),
            new UpdateAppRequest(app.SourceType, app.RepoUrl, app.Chart, app.Version, app.ValuesYaml, app.Yaml, app.AdoptExisting, app.OverwriteSecrets,
                app.TimeoutSeconds, EnvironmentId: environmentId), TestJson.Options, Ct);

    private static async Task NeedsAsync(HttpResponseMessage response, string permission) =>
        Assert.Contains(permission, (await ApiAssert.Error(response, HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired)).Message,
            StringComparison.Ordinal);

    private static string Resource(TestWorkspace ws, Guid clusterId, string path) => ws.Url($"{ClusterEndpoints.Group}/{clusterId}/resources/{path}");

    [Fact]
    public async Task User_DeploysAnApplication_ButDoesNotUninstallIt()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var user = ws.As((await TestMember.CreateAsync(api, ws, WorkspaceRoles.User)).Client);
        var app = await AppTests.CreateAsync(ws, AppTests.Chart((await ClusterRequests.CreateAsync(ws)).Id, "web", Ns()));

        var apply = await ApiAssert.Success<AppRunResponse>(await StartAsync(user, app.Id, AppRunMode.Apply));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(user, apply.Id)).Run.Status);
        await NeedsAsync(await StartAsync(user, app.Id, AppRunMode.Uninstall), Permissions.Apps.Edit);
    }

    [Fact]
    public async Task ProtectedEnvironment_UserPlans_ButNeverAppliesOrCancels()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var user = ws.As((await TestMember.CreateAsync(api, ws, WorkspaceRoles.User)).Client);
        var admin = ws.As((await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin)).Client);
        var prod = await CreateAsync(ws, Create(Prod, isProtected: true));
        var app = await AppTests.CreateAsync(ws, AppTests.Chart((await ClusterRequests.CreateAsync(ws)).Id, "web", Ns()) with { EnvironmentId = prod.Id });

        var plan = await ApiAssert.Success<AppRunResponse>(await StartAsync(user, app.Id, AppRunMode.Plan));
        await AppRunTests.WaitForEndAsync(user, plan.Id);
        await NeedsAsync(await StartAsync(user, app.Id, AppRunMode.Apply), Permissions.Apps.DeployProtected);

        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);
        var apply = await ApiAssert.Success<AppRunResponse>(await StartAsync(admin, app.Id, AppRunMode.Apply));
        await reached;
        await NeedsAsync(await CancelAsync(user, apply.Id), Permissions.Apps.DeployProtected);
        release.SetResult();
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(ws, apply.Id)).Run.Status);
    }

    [Fact]
    public async Task Editor_CannotLiftTheProtection_ByMovingTheApplicationOut()
    {
        await using var own = new ClusterApiFactory();
        var ws = await TestWorkspace.CreateAsync(own);
        var editor = ws.As((await TestMember.CreateAsync(own, ws, WorkspaceRoles.User)).Client);
        await Grants.AddAsync(own, Permissions.Apps.Edit);
        var prod = await CreateAsync(ws, Create(Prod, isProtected: true));
        var app = await AppTests.CreateAsync(ws, AppTests.Chart((await ClusterRequests.CreateAsync(ws)).Id, "web", Ns()) with { EnvironmentId = prod.Id });

        await NeedsAsync(await PutAsync(editor, app, null), Permissions.Apps.DeployProtected);
        await ApiAssert.Success<AppResponse>(await PutAsync(editor, app, prod.Id));
        await ApiAssert.Success<AppResponse>(await PutAsync(ws, app, null));
    }

    [Fact]
    public async Task EnvironmentEditor_CannotUnprotectOrDeleteAProtectedEnvironment()
    {
        await using var own = new ClusterApiFactory();
        var ws = await TestWorkspace.CreateAsync(own);
        var editor = ws.As((await TestMember.CreateAsync(own, ws, WorkspaceRoles.User)).Client);
        await Grants.AddAsync(own, Permissions.Environments.Edit);
        var prod = await CreateAsync(ws, Create(Prod, isProtected: true));
        Task<HttpResponseMessage> Put(bool isProtected) => editor.Client.PutAsJsonAsync(Url(ws, $"/{prod.Id}"),
            new UpdateEnvironmentRequest(Prod, "changed", null, isProtected, null), TestJson.Options, Ct);

        await NeedsAsync(await Put(false), Permissions.Apps.DeployProtected);
        await NeedsAsync(await editor.Client.DeleteAsync(Url(ws, $"/{prod.Id}"), Ct), Permissions.Apps.DeployProtected);
        Assert.True((await ApiAssert.Success<EnvironmentResponse>(await Put(true))).Protected);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(Url(ws, $"/{prod.Id}"), Ct)).StatusCode);
    }

    [Fact]
    public async Task SecretValues_NeedReveal_InTheYamlToo()
    {
        await using var own = new ClusterApiFactory();
        var ws = await TestWorkspace.CreateAsync(own);
        var user = ws.As((await TestMember.CreateAsync(own, ws, WorkspaceRoles.User)).Client);
        await Grants.AddAsync(own, Permissions.Clusters.Edit);
        var clusterId = (await ClusterRequests.ImportAsync(ws)).Id;
        var ns = Ns();
        own.Kube.Put($"/api/v1/namespaces/{ns}/secrets/db", "apiVersion: v1\nkind: Secret\nmetadata: { name: db, resourceVersion: \"3\" }\ndata: { password: aHVudGVyMg== }");
        own.Kube.Put($"/api/v1/namespaces/{ns}/configmaps/cfg", "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg, resourceVersion: \"5\" }\ndata: { mode: slow }");

        await NeedsAsync(await user.Client.GetAsync(Resource(ws, clusterId, $"secrets/db/data?namespace={ns}"), Ct), Permissions.Secrets.Reveal);
        await NeedsAsync(await user.Client.GetAsync(Resource(ws, clusterId, $"secrets/db/yaml?namespace={ns}"), Ct), Permissions.Secrets.Reveal);
        var replace = new ReplaceResourceRequest("apiVersion: v1\nkind: Secret\nmetadata: { name: db }", "3");
        await NeedsAsync(await user.Client.PutAsJsonAsync(Resource(ws, clusterId, $"secrets/db?namespace={ns}"), replace, TestJson.Options, Ct),
            Permissions.Secrets.Edit);
        await Grants.AddAsync(own, Permissions.Secrets.Edit);
        await NeedsAsync(await user.Client.PutAsJsonAsync(Resource(ws, clusterId, $"secrets/db?namespace={ns}"), replace, TestJson.Options, Ct),
            Permissions.Secrets.Reveal);

        var detail = await user.Client.GetAsync(Resource(ws, clusterId, $"secrets/db/detail?namespace={ns}"), Ct); // names and sizes only
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.DoesNotContain("aHVudGVyMg", await detail.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await ApiAssert.Success<ResourceYamlResponse>(await user.Client.GetAsync(Resource(ws, clusterId, $"configmaps/cfg/yaml?namespace={ns}"), Ct));
    }

    [Fact]
    public async Task Restart_ApplicationsFollowTheirEnvironment_OtherWorkloadsNeedClusterEdit()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var user = ws.As((await TestMember.CreateAsync(api, ws, WorkspaceRoles.User)).Client);
        var clusterId = (await ClusterRequests.ImportAsync(ws)).Id;
        var otherCluster = (await ClusterRequests.ImportAsync(ws, "second")).Id;
        var ns = Ns();
        var prod = await CreateAsync(ws, Create(Prod, isProtected: true));
        var open = await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "open", ns));
        var guarded = await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "guarded", ns) with { EnvironmentId = prod.Id });
        var elsewhere = await AppTests.CreateAsync(ws, AppTests.Chart(otherCluster, "elsewhere", ns));
        void Deployment(string name, Guid? appId) => api.Kube.Put($"/apis/apps/v1/namespaces/{ns}/deployments/{name}",
            $"apiVersion: apps/v1\nkind: Deployment\nmetadata: {{ name: {name}, labels: {{ timeops.io/app: \"{appId}\" }} }}\nspec: {{ replicas: 1, template: {{ metadata: {{}} }} }}");
        Deployment("open", open.Id);
        Deployment("guarded", guarded.Id);
        Deployment("system", null);
        Deployment("elsewhere", elsewhere.Id);

        Task<HttpResponseMessage> Restart(string name) => user.Client.PostAsync(Resource(ws, clusterId, $"deployments/{name}/restart?namespace={ns}"), null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, (await Restart("open")).StatusCode);
        await NeedsAsync(await Restart("guarded"), Permissions.Apps.DeployProtected);
        await NeedsAsync(await Restart("system"), Permissions.Clusters.Edit);
        await NeedsAsync(await Restart("elsewhere"), Permissions.Clusters.Edit);
        await NeedsAsync(await user.Client.PostAsJsonAsync(Resource(ws, clusterId, $"deployments/guarded/scale?namespace={ns}"),
            new ScaleWorkloadRequest(0), TestJson.Options, Ct), Permissions.Apps.DeployProtected);
    }

    /// <summary>
    /// A request advances everyone's pending items. The other user's must start as approved, whoever triggers it; the
    /// caller's own protected application is skipped with the reason.
    /// </summary>
    [Fact]
    public async Task SaveAndApply_SkipsTheCallersProtectedApps_AndNeverDropsAnotherUsersItems()
    {
        await using var own = new ClusterApiFactory();
        var ws = await TestWorkspace.CreateAsync(own);
        var user = ws.As((await TestMember.CreateAsync(own, ws, WorkspaceRoles.User)).Client);
        await Grants.AddAsync(own, Permissions.Secrets.Edit);
        var prod = await CreateAsync(ws, Create(Prod, isProtected: true));
        var (userSecret, guarded, open) = await SecretAppsAsync(ws, prod.Id, null);
        var foreign = await TestWorkspace.CreateAsync(own); // the user has no role there
        // Protected too: started later, by the worker or by another user's request, the item must not be checked again.
        var foreignProd = await CreateAsync(foreign, Create(Prod, isProtected: true));
        var (foreignSecret, running, waiting) = await SecretAppsAsync(foreign, foreignProd.Id, foreignProd.Id);

        // Two items on one cluster: the second stays pending while the first runs.
        var release = new TaskCompletionSource();
        var reached = own.Renderer.HoldNext(release.Task);
        var started = await ApplyAsync(foreign, foreignSecret, running, waiting);
        await reached;
        Assert.Equal([SecretApplyItemStatus.Started, SecretApplyItemStatus.Pending], started.Select(r => r.Status));

        var refused = Assert.Single(await ApplyAsync(user, userSecret, guarded));
        Assert.Equal((SecretApplyItemStatus.Skipped, SecretApplyReasons.ProtectedEnvironment), (refused.Status, refused.Reason));
        var allowed = Assert.Single(await ApplyAsync(user, userSecret, open));
        Assert.Equal(SecretApplyItemStatus.Started, allowed.Status);

        release.SetResult();
        await AppRunTests.WaitForEndAsync(foreign, started[0].RunId!.Value);
        await AppRunTests.WaitForEndAsync(ws, allowed.RunId!.Value);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while ((await RunCountAsync(foreign, waiting)) < 2)
        {
            Assert.True(DateTime.UtcNow < deadline, "The other user's pending item never started.");
            await Task.Delay(100, Ct); // polling for the sequencer, not a timing assertion
        }
    }

    private static async Task<int> RunCountAsync(TestWorkspace ws, Guid appId) =>
        (await ApiAssert.Success<TimeOps.Contracts.Common.PagedResponse<AppRunResponse>>(
            await ws.Client.GetAsync(ws.Url($"{AppRunEndpoints.Group}?appId={appId}"), Ct))).Total;

    private static async Task<List<SecretApplyResultResponse>> ApplyAsync(TestWorkspace ws, Guid secretId, params Guid[] appIds) =>
        await ApiAssert.Success<List<SecretApplyResultResponse>>(await ws.Client.PostAsJsonAsync(
            SecretRequests.Url(ws, $"/{secretId}{SecretEndpoints.ApplySuffix}"), new ApplySecretRequest(appIds), TestJson.Options, Ct));

    /// <summary>A secret and two applied applications using it, on one cluster, each then put in its environment.</summary>
    private static async Task<(Guid SecretId, Guid First, Guid Second)> SecretAppsAsync(TestWorkspace ws, Guid? firstEnvironment,
        Guid? secondEnvironment)
    {
        var secret = await SecretRequests.CreateAsync(ws, "DB_PASSWORD", "first-value-1");
        var clusterId = (await ClusterRequests.CreateAsync(ws)).Id;
        var ids = new List<Guid>();
        foreach (var (name, environment) in new[] { ("a", firstEnvironment), ("b", secondEnvironment) })
        {
            var app = await AppTests.CreateAsync(ws, new CreateAppRequest(clusterId, name, Ns(), AppSourceType.Yaml, null, null, null, null,
                "apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { P: \"${{ secrets.DB_PASSWORD }}\" }", false, false, null));
            Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
            if (environment is not null) await ApiAssert.Success<AppResponse>(await PutAsync(ws, app, environment));
            ids.Add(app.Id);
        }
        return (secret.Id, ids[0], ids[1]);
    }
}
