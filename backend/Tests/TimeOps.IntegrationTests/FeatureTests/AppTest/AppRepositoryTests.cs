using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>Repository-level checks of the cluster/application schema (indexes, filters, child rows).</summary>
public sealed class AppRepositoryTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc);

    private async Task<(TestWorkspace Ws, Guid ServerId)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("k3s")));
        return (ws, server.Id);
    }

    private IServiceScope Scope() => api.Services.CreateScope();

    private static App NewApp(Guid workspaceId, Guid clusterId, string name, string ns = "apps") =>
        new(workspaceId, clusterId, name, ns, AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", null,
            "replicaCount: 1", adoptExisting: false, overwriteSecrets: false, App.DefaultTimeoutSeconds, "tester", Now);

    private static async Task<Cluster> AddClusterAsync(IServiceScope scope, Guid workspaceId, Guid serverId, string name = "prod")
    {
        var clusters = scope.ServiceProvider.GetRequiredService<IClusterRepository>();
        var cluster = new Cluster(workspaceId, name, serverId, "tester", Now);
        await clusters.AddAsync(cluster, Ct);
        await clusters.SaveChangesAsync(Ct);
        return cluster;
    }

    [Fact]
    public async Task Cluster_WithNode_RoundTrips()
    {
        var (ws, serverId) = await SeedAsync();
        Guid clusterId;
        using (var scope = Scope())
            clusterId = (await AddClusterAsync(scope, ws.Id, serverId)).Id;

        using (var scope = Scope())
        {
            var clusters = scope.ServiceProvider.GetRequiredService<IClusterRepository>();
            var cluster = await clusters.FindAsync(ws.Id, clusterId, Ct);

            Assert.NotNull(cluster);
            var node = Assert.Single(cluster.Nodes);
            Assert.Equal(serverId, node.ServerId);
            Assert.Equal(ClusterNodeRole.Server, node.Role);
            Assert.Equal(serverId, cluster.PrimaryServerId);
            Assert.Equal(ClusterStatus.Unknown, cluster.Status);
            Assert.True(await clusters.IsServerInClusterAsync(ws.Id, serverId, Ct));
            Assert.True(await clusters.NameExistsAsync(ws.Id, "prod", null, Ct));
            Assert.False(await clusters.NameExistsAsync(ws.Id, "prod", clusterId, Ct));
            Assert.Null(await clusters.FindAsync(Guid.CreateVersion7(), clusterId, Ct));
            Assert.False(await clusters.HasAppsAsync(ws.Id, clusterId, Ct));
        }
    }

    [Fact]
    public async Task List_Apps_FilterAndSort()
    {
        var (ws, serverId) = await SeedAsync();
        var second = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("k3s")));
        using var scope = Scope();
        var prod = await AddClusterAsync(scope, ws.Id, serverId, "prod");
        var other = await AddClusterAsync(scope, ws.Id, second.Id, "other");
        var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
        foreach (var app in new[] { NewApp(ws.Id, prod.Id, "web"), NewApp(ws.Id, prod.Id, "api"), NewApp(ws.Id, other.Id, "worker") })
            await apps.AddAsync(app, Ct);
        await apps.SaveChangesAsync(Ct);

        var (byName, total) = await apps.ListAsync(ws.Id, new AppFilter(prod.Id, null), 0, 10, Ct);
        var (searched, _) = await apps.ListAsync(ws.Id, new AppFilter(null, "work"), 0, 10, Ct);
        var (descending, _) = await apps.ListAsync(ws.Id, new AppFilter(null, null, "name", Descending: true), 0, 2, Ct);

        Assert.Equal(2, total);
        Assert.Equal(["api", "web"], byName.Select(a => a.Name));
        Assert.Equal(["worker"], searched.Select(a => a.Name));
        Assert.Equal(["worker", "web"], descending.Select(a => a.Name));
        Assert.True(await apps.NameExistsAsync(ws.Id, prod.Id, "apps", "web", null, Ct));
        Assert.False(await apps.NameExistsAsync(ws.Id, prod.Id, "other-ns", "web", null, Ct));
        Assert.True(await scope.ServiceProvider.GetRequiredService<IClusterRepository>().HasAppsAsync(ws.Id, prod.Id, Ct));
    }

    [Fact]
    public async Task TryAddRun_SecondActiveOnCluster_ReturnsFalse()
    {
        var (ws, serverId) = await SeedAsync();
        using var scope = Scope();
        var cluster = await AddClusterAsync(scope, ws.Id, serverId);
        var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
        var web = NewApp(ws.Id, cluster.Id, "web");
        var api2 = NewApp(ws.Id, cluster.Id, "api");
        await apps.AddAsync(web, Ct);
        await apps.AddAsync(api2, Ct);
        await apps.SaveChangesAsync(Ct);

        var first = new AppRun(web, AppRunMode.Plan, web.Snapshot(), "tester", Now);
        Assert.True(await apps.TryAddRunAsync(first, Ct));
        Assert.False(await apps.TryAddRunAsync(new AppRun(api2, AppRunMode.Apply, api2.Snapshot(), "tester", Now), Ct));

        var active = await apps.FindActiveRunOnClusterAsync(ws.Id, cluster.Id, Ct);
        Assert.Equal(first.Id, active?.Id);
        Assert.True(await apps.HasActiveRunForServerAsync(ws.Id, serverId, Ct));

        var tracked = await apps.FindRunAsync(ws.Id, first.Id, Ct);
        tracked!.Finish(RunStatus.Succeeded, null, Now);
        await apps.SaveChangesAsync(Ct);
        Assert.True(await apps.TryAddRunAsync(new AppRun(api2, AppRunMode.Apply, api2.Snapshot(), "tester", Now), Ct));
    }

    [Fact]
    public async Task ActiveProvisioningRun_OnClusterServers_IsFound()
    {
        var (ws, serverId) = await SeedAsync();
        using var scope = Scope();
        var runs = scope.ServiceProvider.GetRequiredService<IRunRepository>();

        Assert.False(await runs.HasActiveRunOnServersAsync(ws.Id, [serverId], Ct));
    }

    [Fact]
    public async Task Cluster_Imported_RoundTripsWithoutNodes()
    {
        var (ws, _) = await SeedAsync();
        Guid clusterId;
        using (var scope = Scope())
        {
            var clusters = scope.ServiceProvider.GetRequiredService<IClusterRepository>();
            var cluster = Cluster.Import(ws.Id, "imported", "dp1:ciphertext", "https://203.0.113.10:6443", "default", insecureTls: false, "tester", Now);
            await clusters.AddAsync(cluster, Ct);
            await clusters.SaveChangesAsync(Ct);
            clusterId = cluster.Id;
        }

        using (var scope = Scope())
        {
            var cluster = await scope.ServiceProvider.GetRequiredService<IClusterRepository>().FindAsync(ws.Id, clusterId, Ct);

            Assert.NotNull(cluster);
            Assert.Equal(ClusterSource.Kubeconfig, cluster.Source);
            Assert.Empty(cluster.Nodes);
            Assert.Null(cluster.PrimaryServerId);
            Assert.Equal(("dp1:ciphertext", "https://203.0.113.10:6443", "default"), (cluster.KubeconfigCiphertext, cluster.ApiServer, cluster.ContextName));

            cluster.RecordReachable("v1.33.1+k3s1", Now, nodeCount: 3);
            Assert.Equal(3, cluster.NodeCount);
        }
    }
}
