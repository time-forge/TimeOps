using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Environments;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Environments;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.EnvironmentTest.EnvironmentRequests;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>Environments of Docker applications (spec 2026-12-09-docker-app-environments-design).</summary>
public sealed class DockerEnvironmentTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppsUrl(TestWorkspace ws) => ws.Url(DockerAppEndpoints.Group);
    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");

    private async Task<(TestWorkspace Ws, DockerHostResponse Host)> HostAsync(TestWorkspace? existing = null)
    {
        var ws = existing ?? await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host);
    }

    private static EnvironmentRuleRequest HostRule(Guid? hostId, EnvironmentRuleMode mode) =>
        new(null, "*", mode, EnvironmentRuleTarget.DockerHost, hostId);

    private static Task<HttpResponseMessage> PostAppAsync(TestWorkspace ws, Guid hostId, string name, Guid? environmentId) =>
        ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(hostId, name, Compose, null, EnvironmentId: environmentId),
            TestJson.Options, Ct);

    private static Task<HttpResponseMessage> PutAppAsync(TestWorkspace ws, Guid appId, Guid? environmentId) =>
        ws.Client.PutAsJsonAsync(AppUrl(ws, appId), new UpdateDockerAppRequest(Compose, null, EnvironmentId: environmentId), TestJson.Options, Ct);

    private static Task<HttpResponseMessage> StartAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode, string? confirm = null) =>
        ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}", new StartDockerAppRunRequest(mode, ConfirmEnvironment: confirm),
            TestJson.Options, Ct);

    private static async Task<RunStatus> WaitAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{runId}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail.Run.Status;
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    [Fact]
    public async Task Create_WithEnvironment_ShowsTheLabel_AndTheListFilters()
    {
        var (ws, host) = await HostAsync();
        var dev = await CreateAsync(ws, Create("dev"));
        var labelled = await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "shop", dev.Id));
        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "blog", null));

        Assert.Equal(dev.Id, labelled.Environment?.Id);
        Assert.Equal("dev", labelled.Environment?.Name);
        var filtered = await ApiAssert.Success<PagedResponse<DockerAppSummaryResponse>>(
            await ws.Client.GetAsync($"{AppsUrl(ws)}?environmentId={dev.Id}", Ct));
        var only = Assert.Single(filtered.Items);
        Assert.Equal("shop", only.Name);
        Assert.Equal(dev.Id, only.Environment?.Id);
        Assert.Equal(1, (await ListAsync(ws)).Single().DockerApplicationCount);
        Assert.Equal(0, (await ListAsync(ws)).Single().ApplicationCount);
    }

    [Fact]
    public async Task Create_UnknownEnvironment_ReturnsNotFound()
    {
        var (ws, host) = await HostAsync();
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "shop", Guid.NewGuid()), HttpStatusCode.NotFound, EnvironmentErrors.Codes.NotFound);
    }

    [Fact]
    public async Task OnlyRule_OnTheHost_RefusesOtherEnvironments_AndNone()
    {
        var (ws, host) = await HostAsync();
        var (_, other) = await HostAsync(ws);
        var dev = await CreateAsync(ws, Create("dev"));
        var prod = await CreateAsync(ws, Create("prod", false, HostRule(host.Id, EnvironmentRuleMode.Only)));

        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "shop", dev.Id), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.NotAllowed);
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "shop", null), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.NotAllowed);
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "shop", prod.Id));
        await ApiAssert.Error(await PutAppAsync(ws, app.Id, dev.Id), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.NotAllowed);
        // The rule names one host: the other takes anything.
        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, other.Id, "shop", dev.Id));
    }

    [Fact]
    public async Task ClusterRules_NeverMatchADockerHost()
    {
        var (ws, host) = await HostAsync();
        await CreateAsync(ws, Create("prod", false, new EnvironmentRuleRequest(null, "*", EnvironmentRuleMode.Only)));

        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "shop", null));
        var match = await ApiAssert.Success<EnvironmentMatchResponse>(
            await ws.Client.GetAsync(Url(ws, $"{EnvironmentEndpoints.MatchDockerHost}?dockerHostId={host.Id}"), Ct));
        Assert.Null(match.DefaultEnvironmentId);
        Assert.Empty(match.AllowedEnvironmentIds);
    }

    [Fact]
    public async Task Match_DockerHost_PrefersTheNamedHost_OverAnyHost()
    {
        var (ws, host) = await HostAsync();
        await CreateAsync(ws, Create("dev", false, HostRule(null, EnvironmentRuleMode.Default)));
        var prod = await CreateAsync(ws, Create("prod", false, HostRule(host.Id, EnvironmentRuleMode.Default)));

        var match = await ApiAssert.Success<EnvironmentMatchResponse>(
            await ws.Client.GetAsync(Url(ws, $"{EnvironmentEndpoints.MatchDockerHost}?dockerHostId={host.Id}"), Ct));
        Assert.Equal(prod.Id, match.DefaultEnvironmentId);
    }

    [Fact]
    public async Task Rules_DockerHostTarget_AreValidated_AndNameTheHost()
    {
        var (ws, host) = await HostAsync();
        await ApiAssert.Error(await PostAsync(ws, Create("a", false, new EnvironmentRuleRequest(Guid.NewGuid(), "*", EnvironmentRuleMode.Only,
            EnvironmentRuleTarget.DockerHost))), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAsync(ws, Create("a", false, new EnvironmentRuleRequest(null, "prd-*", EnvironmentRuleMode.Only,
            EnvironmentRuleTarget.DockerHost))), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAsync(ws, Create("a", false, new EnvironmentRuleRequest(null, "*", EnvironmentRuleMode.Only,
            EnvironmentRuleTarget.Cluster, host.Id))), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAsync(ws, Create("a", false, HostRule(Guid.NewGuid(), EnvironmentRuleMode.Only))),
            HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);

        var created = await CreateAsync(ws, Create("prod", false, HostRule(host.Id, EnvironmentRuleMode.Only)));
        var rule = Assert.Single(created.Rules);
        Assert.Equal(EnvironmentRuleTarget.DockerHost, rule.Target);
        Assert.Equal(host.Id, rule.DockerHostId);
        Assert.Equal(host.Name, rule.DockerHostName);
        Assert.Null(rule.ClusterId);
    }

    [Fact]
    public async Task Violations_CountDockerApplications_SavedBeforeTheRule()
    {
        var (ws, host) = await HostAsync();
        var dev = await CreateAsync(ws, Create("dev"));
        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "shop", dev.Id));
        await CreateAsync(ws, Create("prod", false, HostRule(host.Id, EnvironmentRuleMode.Only)));

        Assert.Equal(1, (await ListAsync(ws)).Single(e => e.Id == dev.Id).Violations);
    }

    [Fact]
    public async Task Update_NullEnvironment_RemovesTheLabel_AndDeletingTheEnvironmentKeepsTheApp()
    {
        var (ws, host) = await HostAsync();
        var dev = await CreateAsync(ws, Create("dev"));
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "shop", dev.Id));
        Assert.Null((await ApiAssert.Success<DockerAppResponse>(await PutAppAsync(ws, app.Id, null))).Environment);

        await ApiAssert.Success<DockerAppResponse>(await PutAppAsync(ws, app.Id, dev.Id));
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(Url(ws, $"/{dev.Id}"), Ct)).StatusCode);
        Assert.Null((await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct))).Environment);
    }

    [Fact]
    public async Task DeletingTheDockerHost_RemovesItsRules()
    {
        var (ws, host) = await HostAsync();
        var prod = await CreateAsync(ws, Create("prod", false, HostRule(host.Id, EnvironmentRuleMode.Only)));

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ws.Url($"{DockerHostEndpoints.Group}/{host.Id}"), Ct)).StatusCode);

        Assert.Empty((await ListAsync(ws)).Single(e => e.Id == prod.Id).Rules);
    }

    [Fact]
    public async Task Protected_ApplyAndUninstall_NeedTheName_PlanDoesNot()
    {
        var (ws, host) = await HostAsync();
        var prod = await CreateAsync(ws, Create("prod", isProtected: true));
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, host.Id, "shop", prod.Id));
        Assert.True(app.Environment?.Protected);

        var plan = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, app.Id, DockerAppRunMode.Plan));
        Assert.Equal(RunStatus.Succeeded, await WaitAsync(ws, plan.Id));
        await ApiAssert.Error(await StartAsync(ws, app.Id, DockerAppRunMode.Apply), HttpStatusCode.BadRequest,
            EnvironmentErrors.Codes.ConfirmationRequired);
        await ApiAssert.Error(await StartAsync(ws, app.Id, DockerAppRunMode.Apply, "dev"), HttpStatusCode.BadRequest,
            EnvironmentErrors.Codes.ConfirmationRequired);
        var apply = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, app.Id, DockerAppRunMode.Apply, " PROD "));
        Assert.Equal(RunStatus.Succeeded, await WaitAsync(ws, apply.Id));

        await ApiAssert.Error(await StartAsync(ws, app.Id, DockerAppRunMode.Uninstall), HttpStatusCode.BadRequest,
            EnvironmentErrors.Codes.ConfirmationRequired);
        // Delete with uninstall passes the name to its uninstall run.
        await ApiAssert.Error(await ws.Client.DeleteAsync($"{AppUrl(ws, app.Id)}?uninstall=true", Ct), HttpStatusCode.BadRequest,
            EnvironmentErrors.Codes.ConfirmationRequired);
        Assert.Equal(HttpStatusCode.NoContent,
            (await ws.Client.DeleteAsync($"{AppUrl(ws, app.Id)}?uninstall=true&confirmEnvironment=prod", Ct)).StatusCode);
    }

    [Fact]
    public async Task SystemApplication_TakesNoEnvironment()
    {
        var (ws, host) = await HostAsync();
        var dev = await CreateAsync(ws, Create("dev"));
        var installed = await ApiAssert.Success<DockerProxyInstallResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{DockerHostEndpoints.Group}/{host.Id}{DockerProxyEndpoints.Proxy}"), new InstallDockerProxyRequest("ops@example.com", true, null),
            TestJson.Options, Ct));
        Assert.Equal(RunStatus.Succeeded, await WaitAsync(ws, installed.RunId));
        var proxy = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, installed.AppId), Ct));

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(AppUrl(ws, proxy.Id),
                new UpdateDockerAppRequest(null, null, Inputs: proxy.Inputs.ToDictionary(p => p.Key, p => (string?)p.Value), EnvironmentId: dev.Id),
                TestJson.Options, Ct),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.SystemEnvironment);
    }
}
