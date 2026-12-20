using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Environments;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Environments;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Contracts.Secrets;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.EnvironmentTest.EnvironmentRequests;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.EnvironmentTest;

/// <summary>Applications labelled with environments: placement rules, protected runs, scopes by environment.</summary>
public sealed class AppEnvironmentTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(TestWorkspace Ws, Guid ClusterId)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        return (ws, (await ClusterRequests.CreateAsync(ws)).Id);
    }

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..8];

    private static UpdateAppRequest Update(AppResponse app, Guid? environmentId) =>
        new(app.SourceType, app.RepoUrl, app.Chart, app.Version, app.ValuesYaml, app.Yaml, app.AdoptExisting, app.OverwriteSecrets,
            app.TimeoutSeconds, EnvironmentId: environmentId);

    private static Task<HttpResponseMessage> PutAppAsync(TestWorkspace ws, Guid appId, UpdateAppRequest request) =>
        ws.Client.PutAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{appId}"), request, TestJson.Options, Ct);

    private static Task<HttpResponseMessage> StartAsync(TestWorkspace ws, Guid appId, AppRunMode mode, string? confirm) =>
        ws.Client.PostAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{appId}{AppRunEndpoints.AppRuns}"),
            new StartAppRunRequest(mode, null, confirm), TestJson.Options, Ct);

    [Fact]
    public async Task Create_WithEnvironment_ReturnsIt_AndListFilters()
    {
        var (ws, clusterId) = await SeedAsync();
        var dev = await CreateAsync(ws, new CreateEnvironmentRequest("dev", null, "info", false, null));
        var labelled = await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "web", Ns()) with { EnvironmentId = dev.Id });
        await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "other", Ns()));

        Assert.Equal(new AppEnvironmentResponse(dev.Id, "dev", "info", false), labelled.Environment);
        var page = await ApiAssert.Success<PagedResponse<AppSummaryResponse>>(
            await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}?environmentId={dev.Id}"), Ct));
        Assert.Equal(labelled.Id, Assert.Single(page.Items).Id);
        Assert.Equal("dev", page.Items[0].Environment!.Name);
    }

    [Fact]
    public async Task Create_EnvironmentOfOtherWorkspace_ReturnsEnvironmentNotFound()
    {
        var (ws, clusterId) = await SeedAsync();
        var other = await TestWorkspace.CreateAsync(api);
        var foreign = await CreateAsync(other, Create("dev"));

        await ApiAssert.Error(await AppTests.PostAsync(ws, AppTests.Chart(clusterId, "web", Ns()) with { EnvironmentId = foreign.Id }),
            HttpStatusCode.NotFound, EnvironmentErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Create_OnlyRule_RefusesOtherEnvironmentAndNone()
    {
        var (ws, clusterId) = await SeedAsync();
        var prod = await CreateAsync(ws, Create("prod", false, new EnvironmentRuleRequest(clusterId, "prd-*", EnvironmentRuleMode.Only)));
        var dev = await CreateAsync(ws, Create("dev"));

        await ApiAssert.Error(await AppTests.PostAsync(ws, AppTests.Chart(clusterId, "web", "prd-apps") with { EnvironmentId = dev.Id }),
            HttpStatusCode.BadRequest, EnvironmentErrors.Codes.NotAllowed);
        await ApiAssert.Error(await AppTests.PostAsync(ws, AppTests.Chart(clusterId, "web", "prd-apps")),
            HttpStatusCode.BadRequest, EnvironmentErrors.Codes.NotAllowed);
        await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "web", "prd-apps") with { EnvironmentId = prod.Id });
    }

    [Fact]
    public async Task Update_ChangeEnvironment_CheckedAgain()
    {
        var (ws, clusterId) = await SeedAsync();
        var prod = await CreateAsync(ws, Create("prod", false, new EnvironmentRuleRequest(clusterId, "prd-*", EnvironmentRuleMode.Only)));
        var dev = await CreateAsync(ws, Create("dev"));
        var app = await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "web", "prd-web") with { EnvironmentId = prod.Id });

        await ApiAssert.Error(await PutAppAsync(ws, app.Id, Update(app, dev.Id)), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.NotAllowed);
        var kept = await ApiAssert.Success<AppResponse>(await PutAppAsync(ws, app.Id, Update(app, prod.Id)));
        Assert.Equal(prod.Id, kept.Environment!.Id);
    }

    [Fact]
    public async Task Protected_ApplyNeedsTheName_PlanDoesNot()
    {
        var (ws, clusterId) = await SeedAsync();
        var prod = await CreateAsync(ws, Create("Prod", isProtected: true));
        var app = await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "web", Ns()) with { EnvironmentId = prod.Id });

        await ApiAssert.Error(await StartAsync(ws, app.Id, AppRunMode.Apply, null), HttpStatusCode.BadRequest,
            EnvironmentErrors.Codes.ConfirmationRequired);
        await ApiAssert.Error(await StartAsync(ws, app.Id, AppRunMode.Apply, "staging"), HttpStatusCode.BadRequest,
            EnvironmentErrors.Codes.ConfirmationRequired);
        var plan = await ApiAssert.Success<AppRunResponse>(await StartAsync(ws, app.Id, AppRunMode.Plan, null));
        await AppRunTests.WaitForEndAsync(ws, plan.Id);
        var apply = await ApiAssert.Success<AppRunResponse>(await StartAsync(ws, app.Id, AppRunMode.Apply, " prod "));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.WaitForEndAsync(ws, apply.Id)).Run.Status);
    }

    [Fact]
    public async Task SaveAndApply_ProtectedApplicationSelected_RunStarts()
    {
        var (ws, clusterId) = await SeedAsync();
        var secret = await ApiAssert.Success<WorkspaceSecretResponse>(await ws.Client.PostAsJsonAsync(SecretRequests.Url(ws),
            new CreateSecretRequest("DB_PASSWORD", "v1", null, null), TestJson.Options, Ct));
        var app = await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "web", Ns(), values: "password: ${{ secrets.DB_PASSWORD }}"));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        var prod = await CreateAsync(ws, Create("prod", isProtected: true));
        await ApiAssert.Success<AppResponse>(await PutAppAsync(ws, app.Id, Update(app, prod.Id)));

        var results = await ApiAssert.Success<List<SecretApplyResultResponse>>(await ws.Client.PostAsJsonAsync(
            SecretRequests.Url(ws, $"/{secret.Id}/apply"), new ApplySecretRequest([app.Id]), TestJson.Options, Ct));

        var result = Assert.Single(results);
        Assert.Equal(ApplyItemStatus.Started, result.Status);
        await AppRunTests.WaitForEndAsync(ws, result.RunId!.Value);
    }

    [Fact]
    public async Task Scope_WithEnvironment_DeniesOtherEnvironment()
    {
        var (ws, clusterId) = await SeedAsync();
        var prod = await CreateAsync(ws, Create("prod"));
        var dev = await CreateAsync(ws, Create("dev"));
        var group = await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PostAsJsonAsync(ws.Url(VariableGroupEndpoints.Group),
            new CreateVariableGroupRequest("prod-only", null, [new VariableGroupScopeRequest(null, "*", prod.Id)]), TestJson.Options, Ct));
        Assert.Equal("prod", Assert.Single(group.Scopes).EnvironmentName);

        await ApiAssert.Error(await AppTests.PostAsync(ws, AppTests.Chart(clusterId, "web", Ns()) with
            {
                EnvironmentId = dev.Id, VariableGroupIds = [group.Id],
            }),
            HttpStatusCode.BadRequest, AppErrors.Codes.VariableGroupNotAllowed);
        await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "web", Ns()) with { EnvironmentId = prod.Id, VariableGroupIds = [group.Id] });
    }

    [Fact]
    public async Task Scope_UnknownEnvironment_ReturnsEnvironmentNotFound()
    {
        var (ws, _) = await SeedAsync();
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(ws.Url(VariableGroupEndpoints.Group),
                new CreateVariableGroupRequest("ghost", null, [new VariableGroupScopeRequest(null, "*", Guid.NewGuid())]), TestJson.Options, Ct),
            HttpStatusCode.NotFound, EnvironmentErrors.Codes.NotFound);
    }
}
