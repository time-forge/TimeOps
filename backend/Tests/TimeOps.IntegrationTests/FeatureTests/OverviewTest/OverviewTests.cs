using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Overview;
using TimeOps.Contracts.Settings;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using RuntimeMode = TimeOps.Contracts.Settings.RuntimeMode;

namespace TimeOps.IntegrationTests.FeatureTests.OverviewTest;

/// <summary>The Overview page (spec 2026-12-08-overview-by-runtime-design): what each runtime mode returns.</summary>
public sealed class OverviewTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<OverviewResponse> GetAsync(TestWorkspace ws) =>
        await ApiAssert.Success<OverviewResponse>(await ws.Client.GetAsync(ws.Url(OverviewEndpoints.Group), Ct));

    private static async Task SetModeAsync(TestWorkspace ws, RuntimeMode mode) =>
        await ApiAssert.Success<NavigationSettingsResponse>(await ws.Client.PutAsJsonAsync(
            ws.Url(WorkspaceSettingsEndpoints.Group + WorkspaceSettingsEndpoints.Navigation), new UpdateNavigationSettingsRequest(mode),
            TestJson.Options, Ct));

    /// <summary>A k3s server with a cluster on it, a Docker host on the same server with one app and one Docker run.</summary>
    private async Task<TestWorkspace> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(FakeSshConnector.K3sPrefix)));
        await ApiAssert.Success<TimeOps.Contracts.Clusters.ClusterResponse>(await ClusterRequests.PostFromServerAsync(ws, server.Id));

        using var scope = api.Services.CreateScope();
        var now = DateTime.UtcNow;
        var hosts = scope.ServiceProvider.GetRequiredService<IDockerHostRepository>();
        var host = new DockerHost(ws.Id, "docker", server.Id, "tester", now);
        await hosts.AddAsync(host, Ct);
        await hosts.SaveChangesAsync(Ct);
        var apps = scope.ServiceProvider.GetRequiredService<IDockerAppRepository>();
        var app = new DockerApp(ws.Id, host.Id, "shop", "dp1:ciphertext", DockerApp.DefaultTimeoutSeconds, "tester", now);
        await apps.AddAsync(app, Ct);
        await apps.SaveChangesAsync(Ct);
        var run = new DockerAppRun(app, DockerAppRunMode.Plan, app.ComposeCiphertext, app.VariableGroupIdsJson(), null, app.ConfigVersion, "tester",
            now.AddMinutes(1));
        Assert.True(await apps.TryAddRunAsync(run, Ct));
        return ws;
    }

    [Fact]
    public async Task DefaultMode_IsDocker_WithoutKubernetes()
    {
        var ws = await SeedAsync();

        var overview = await GetAsync(ws);

        Assert.Equal(RuntimeMode.Docker, overview.RuntimeMode);
        Assert.Equal(1, overview.Servers.Total);
        Assert.Null(overview.Kubernetes);
        Assert.NotNull(overview.Docker);
        Assert.Equal(1, overview.Docker.HostCount);
        Assert.Equal(1, overview.Docker.AppCount);
        Assert.Equal(0, overview.Docker.DeployedAppCount);
        var host = Assert.Single(overview.Docker.Hosts);
        Assert.Equal("docker", host.Name);
        Assert.Equal(1, host.AppCount);
        Assert.Contains(overview.Runs.Recent, r => r.Kind == OverviewRunKind.DockerApp && r.Target == "shop" && r.Action == "plan");
        Assert.DoesNotContain(overview.Runs.Recent, r => r.Kind == OverviewRunKind.Application);
    }

    [Fact]
    public async Task KubernetesMode_HidesDocker_AndItsRuns()
    {
        var ws = await SeedAsync();
        await SetModeAsync(ws, RuntimeMode.Kubernetes);

        var overview = await GetAsync(ws);

        Assert.Null(overview.Docker);
        Assert.NotNull(overview.Kubernetes);
        Assert.Equal(1, overview.Kubernetes.ClusterCount);
        Assert.Single(overview.Kubernetes.Clusters);
        Assert.DoesNotContain(overview.Runs.Recent, r => r.Kind == OverviewRunKind.DockerApp);
    }

    [Fact]
    public async Task AllMode_ReturnsBoth_RunsNewestFirst()
    {
        var ws = await SeedAsync();
        await SetModeAsync(ws, RuntimeMode.All);

        var overview = await GetAsync(ws);

        Assert.NotNull(overview.Docker);
        Assert.NotNull(overview.Kubernetes);
        Assert.True(overview.Runs.Recent.Count <= OverviewLimits.RecentRuns);
        Assert.Equal(overview.Runs.Recent.OrderByDescending(r => r.QueuedAt).Select(r => r.Id), overview.Runs.Recent.Select(r => r.Id));
        Assert.True(overview.Runs.Total >= overview.Runs.Recent.Count);
    }

    [Fact]
    public async Task EmptyWorkspace_ReturnsZeros()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var overview = await GetAsync(ws);

        Assert.Equal(0, overview.Servers.Total);
        Assert.Equal(0, overview.Runs.Total);
        Assert.Empty(overview.Runs.Recent);
        Assert.Equal(0, overview.Docker!.HostCount);
        Assert.Empty(overview.Docker.Hosts);
    }

    [Fact]
    public async Task UnknownWorkspace_ReturnsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        await ApiAssert.Error(await client.GetAsync($"{TestWorkspace.Route}/{Guid.NewGuid()}{OverviewEndpoints.Group}", Ct),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
    }
}
