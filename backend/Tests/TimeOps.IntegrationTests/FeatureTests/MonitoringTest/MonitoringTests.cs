using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Monitoring;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.MonitoringTest;

/// <summary>The monitoring overview: servers, clusters, application health from pods, and the issues list.</summary>
public sealed class MonitoringTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<MonitoringOverviewResponse> OverviewAsync(TestWorkspace ws) =>
        await ApiAssert.Success<MonitoringOverviewResponse>(
            await ws.Client.GetAsync(ws.Url(MonitoringEndpoints.Group + MonitoringEndpoints.Overview), Ct));

    private static string Ns() => "mon-" + Guid.NewGuid().ToString("N")[..10];

    private void PutPod(string ns, string name, Guid appId, string state, int restarts = 0) =>
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/{name}", $$"""
            apiVersion: v1
            kind: Pod
            metadata:
              name: {{name}}
              namespace: {{ns}}
              uid: {{Guid.NewGuid()}}
              labels: { timeops.io/app: "{{appId}}" }
            spec: { containers: [{ name: app, image: web:1 }] }
            status:
              phase: Running
              containerStatuses:
                - { name: app, ready: {{(state == "running" ? "true" : "false")}}, restartCount: {{restarts}}, state: { {{(state == "running" ? "running: {}" : $"waiting: {{ reason: {state} }}")}} } }
            """);

    [Fact]
    public async Task Overview_FailingPod_DegradesItsApplication_AndIsAnIssue()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var clusterId = (await ClusterRequests.CreateAsync(ws)).Id;
        var ns = Ns();
        var app = await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "web", ns));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        PutPod(ns, "web-ok", app.Id, "running");
        PutPod(ns, "web-bad", app.Id, "CrashLoopBackOff", restarts: 7);

        var overview = await OverviewAsync(ws);

        var cluster = Assert.Single(overview.Clusters);
        Assert.True(cluster.Reachable);
        var row = Assert.Single(overview.Applications);
        Assert.Equal(MonitoringHealth.Degraded, row.Health);
        Assert.Equal(1, row.PodsReady);
        Assert.Equal(2, row.PodsTotal);
        Assert.Equal(7, row.Restarts);
        Assert.Contains(overview.Issues, i => i.Kind == MonitoringIssueKind.Application && i.AppId == app.Id
                                              && i.Severity == MonitoringSeverity.Critical);
        Assert.Contains(overview.Issues, i => i.Kind == MonitoringIssueKind.Pod && i.Name == "web-bad");
    }

    [Fact]
    public async Task Overview_NeverApplied_IsNotDeployed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var clusterId = (await ClusterRequests.CreateAsync(ws)).Id;
        await AppTests.CreateAsync(ws, AppTests.Chart(clusterId, "draft", Ns()));

        Assert.Equal(MonitoringHealth.NotDeployed, Assert.Single((await OverviewAsync(ws)).Applications).Health);
    }

    [Fact]
    public async Task Overview_UnreachableCluster_IsReportedNotFailed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws, "far", $"https://{ClusterApiFactory.UnreachableApiPrefix}.example.test:6443");

        var overview = await OverviewAsync(ws);

        var row = Assert.Single(overview.Clusters);
        Assert.False(row.Reachable);
        Assert.NotNull(row.Error);
        Assert.Contains(overview.Issues, i => i.Kind == MonitoringIssueKind.Cluster && i.ClusterId == cluster.Id);
    }

    [Fact]
    public async Task Overview_ListsServersWithTheirLatestSample()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost()));

        var row = Assert.Single((await OverviewAsync(ws)).Servers);

        Assert.Equal(server.Id, row.Id);
        Assert.NotNull(row.CpuPercent);
        Assert.NotEmpty(row.History);
    }

    [Fact]
    public async Task Overview_EmptyWorkspace_IsEmpty()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var overview = await OverviewAsync(ws);
        Assert.Empty(overview.Servers);
        Assert.Empty(overview.Clusters);
        Assert.Empty(overview.Issues);
    }
}
