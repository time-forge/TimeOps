using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Environments;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Secrets;
using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.EnvironmentTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using AppRunMode = TimeOps.Contracts.Apps.AppRunMode;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.VariableTest;

/// <summary>"Save and apply" of a variable: the same queue and order as a secret's.</summary>
public sealed class VariableApplyTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);
    private const string Old = "https://a.example.com";
    private const string New = "https://b.example.com";
    private const string UsesVariable = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg }\ndata: { V: \"${{ vars.API_URL }}\" }";
    private const string UsesSecret = "apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { P: \"${{ secrets.DB_PASSWORD }}\" }";

    private sealed record Deployed(Guid AppId, string Ns, Guid RunId);

    private static async Task<(TestWorkspace Ws, Guid VariableId, Guid ClusterId)> SeedAsync(ClusterApiFactory api)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Old);
        return (ws, variable.Id, (await ClusterRequests.CreateAsync(ws, "c-" + Guid.NewGuid().ToString("N")[..8])).Id);
    }

    private static Task<AppResponse> CreateAppAsync(TestWorkspace ws, Guid clusterId, string name, string ns, string yaml = UsesVariable,
        Guid? environmentId = null) =>
        AppTests.CreateAsync(ws, new CreateAppRequest(clusterId, name, ns, AppSourceType.Yaml, null, null, null, null, yaml, false, false, null)
            with { EnvironmentId = environmentId });

    private static async Task<Deployed> DeployedAsync(TestWorkspace ws, Guid clusterId, string name, string yaml = UsesVariable)
    {
        var ns = "ns-" + Guid.NewGuid().ToString("N")[..12];
        var app = await CreateAppAsync(ws, clusterId, name, ns, yaml);
        var done = await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply);
        Assert.True(done.Run.Status == RunStatus.Succeeded, done.Run.ErrorMessage);
        return new Deployed(app.Id, ns, done.Run.Id);
    }

    private static Task<HttpResponseMessage> PostApplyAsync(TestWorkspace ws, Guid variableId, params Guid[] appIds) =>
        ws.Client.PostAsJsonAsync(VariableRequests.Url(ws, $"/{variableId}{VariableEndpoints.ApplySuffix}"), new ApplyVariableRequest(appIds),
            TestJson.Options, Ct);

    private static async Task<List<SecretApplyResultResponse>> ApplyAsync(TestWorkspace ws, Guid variableId, params Guid[] appIds) =>
        await ApiAssert.Success<List<SecretApplyResultResponse>>(await PostApplyAsync(ws, variableId, appIds));

    private static async Task<IReadOnlyList<AppRunResponse>> RunsAsync(TestWorkspace ws, Guid appId) =>
        (await ApiAssert.Success<PagedResponse<AppRunResponse>>(await ws.Client.GetAsync(ws.Url($"{AppRunEndpoints.Group}?appId={appId}"), Ct))).Items;

    private string? Live(Deployed app) => (string?)api.Kube.Objects[$"/api/v1/namespaces/{app.Ns}/configmaps/cfg"]["data"]!["V"];

    [Fact]
    public async Task Apply_RerunsLastApply_WithTheNewValue()
    {
        var (ws, variableId, cluster) = await SeedAsync(api);
        var app = await DeployedAsync(ws, cluster, "web");
        Assert.Equal(Old, Live(app));
        await VariableRequests.PutAsync(ws, variableId, New);

        var result = Assert.Single(await ApplyAsync(ws, variableId, app.AppId));

        Assert.Equal(SecretApplyItemStatus.Started, result.Status);
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(ws, result.RunId!.Value)).Run.Status);
        Assert.Equal(New, Live(app));
    }

    /// <summary>One queue for both kinds: a secret's apply and a variable's never run on one cluster at the same time.</summary>
    [Fact]
    public async Task Apply_SecretAndVariableItems_SameCluster_RunOneAfterTheOther()
    {
        var (ws, variableId, cluster) = await SeedAsync(api);
        var secret = await SecretRequests.CreateAsync(ws, "DB_PASSWORD", "first-value-1");
        var withSecret = await DeployedAsync(ws, cluster, "a", UsesSecret);
        var withVariable = await DeployedAsync(ws, cluster, "b");
        await VariableRequests.PutAsync(ws, variableId, New);
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);

        var first = await ApiAssert.Success<List<SecretApplyResultResponse>>(await ws.Client.PostAsJsonAsync(
            SecretRequests.Url(ws, $"/{secret.Id}{SecretEndpoints.ApplySuffix}"), new ApplySecretRequest([withSecret.AppId]), TestJson.Options, Ct));
        await reached;
        var second = Assert.Single(await ApplyAsync(ws, variableId, withVariable.AppId));

        Assert.Equal((SecretApplyItemStatus.Started, SecretApplyItemStatus.Pending), (first[0].Status, second.Status));
        Assert.Single(await RunsAsync(ws, withVariable.AppId));
        release.SetResult();
        var deadline = DateTime.UtcNow + WaitLimit;
        AppRunResponse? run;
        while ((run = (await RunsAsync(ws, withVariable.AppId)).FirstOrDefault(r => r.Id != withVariable.RunId)) is null)
        {
            Assert.True(DateTime.UtcNow < deadline, "The variable's item never started.");
            await Task.Delay(100, Ct); // polling for the sequencer, not a timing assertion
        }
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(ws, run.Id)).Run.Status);
        Assert.Equal(New, Live(withVariable));
    }

    [Fact]
    public async Task Apply_NotUsing_NeverApplied_Duplicate_Unknown_AreSkippedWithReason()
    {
        var (ws, variableId, cluster) = await SeedAsync(api);
        var other = await CreateAppAsync(ws, cluster, "other", "apps", AppRunTests.ConfigMap());
        var fresh = await CreateAppAsync(ws, cluster, "fresh", "apps");

        // An id that is no Kubernetes application (a Docker application's, or none) is not found.
        var results = await ApplyAsync(ws, variableId, other.Id, fresh.Id, fresh.Id, Guid.CreateVersion7());

        Assert.All(results, r => Assert.Equal((SecretApplyItemStatus.Skipped, null), (r.Status, r.RunId)));
        Assert.Equal([SecretApplyReasons.VariableNotUsing, SecretApplyReasons.NeverApplied, SecretApplyReasons.Duplicate, SecretApplyReasons.AppNotFound],
            results.Select(r => r.Reason));
    }

    /// <summary>A later attached group holds the name: another variable's value is what the application runs with.</summary>
    [Fact]
    public async Task Apply_ShadowedVariable_IsSkipped()
    {
        var (ws, variableId, cluster) = await SeedAsync(api);
        var prod = await VariableRequests.GroupAsync(ws, "prod");
        await VariableRequests.CreateAsync(ws, "API_URL", New, prod.Id);
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster, "web", "ns-" + Guid.NewGuid().ToString("N")[..12], AppSourceType.Yaml,
            null, null, null, null, UsesVariable, false, false, null, null, null, [ws.Id, prod.Id]));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);

        Assert.Equal(SecretApplyReasons.VariableNotUsing, Assert.Single(await ApplyAsync(ws, variableId, app.Id)).Reason);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Apply_NeedsBothPermissions_AndTheProtectedEnvironment()
    {
        await using var own = new ClusterApiFactory(); // grants are installation-wide
        var (ws, variableId, cluster) = await SeedAsync(own);
        var prod = await EnvironmentRequests.CreateAsync(ws, EnvironmentRequests.Create("prod", isProtected: true));
        var app = await CreateAppAsync(ws, cluster, "web", "apps", environmentId: prod.Id);
        var member = ws.As((await TestMember.CreateAsync(own, ws, WorkspaceRoles.User)).Client);

        // A user may deploy by default, but not change variables.
        var denied = await ApiAssert.Error(await PostApplyAsync(member, variableId, app.Id), HttpStatusCode.Forbidden,
            WorkspaceErrors.Codes.PermissionRequired);
        Assert.Contains(Permissions.Variables.Edit, denied.Message, StringComparison.Ordinal);
        await Grants.AddAsync(own, Permissions.Variables.Edit);

        Assert.Equal(SecretApplyReasons.ProtectedEnvironment, Assert.Single(await ApplyAsync(member, variableId, app.Id)).Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Apply_NoAppsOrTooMany_IsBadRequest(int count)
    {
        var (ws, variableId, _) = await SeedAsync(api);

        await ApiAssert.Error(await PostApplyAsync(ws, variableId, [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())]),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Apply_OtherWorkspacesVariableOrApp_IsNotReached()
    {
        var (ws, variableId, cluster) = await SeedAsync(api);
        var app = await DeployedAsync(ws, cluster, "web");
        var (other, otherVariable, _) = await SeedAsync(api);

        await ApiAssert.Error(await PostApplyAsync(other, variableId, app.AppId), HttpStatusCode.NotFound, VariableErrors.Codes.NotFound);
        Assert.Equal(SecretApplyReasons.AppNotFound, Assert.Single(await ApplyAsync(other, otherVariable, app.AppId)).Reason);
    }
}
