using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Clusters;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using ClusterStatus = TimeOps.Contracts.Clusters.ClusterStatus;
using ClusterNodeRole = TimeOps.Contracts.Clusters.ClusterNodeRole;

namespace TimeOps.IntegrationTests.FeatureTests.ClusterTest;

public sealed class ClusterTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateFromServer_K3sServer_CreatesSingleNodeCluster()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var serverId = await ClusterRequests.K3sServerAsync(ws);

        var cluster = await ApiAssert.Success<ClusterResponse>(await ClusterRequests.PostFromServerAsync(ws, serverId));

        Assert.Equal("prod", cluster.Name);
        Assert.Equal(1, cluster.NodeCount);
        var node = Assert.Single(cluster.Nodes);
        Assert.Equal(serverId, node.ServerId);
        Assert.Equal(ClusterNodeRole.Server, node.Role);
        Assert.Equal(ClusterStatus.Ready, cluster.Status);
        Assert.Equal("v1.37.1+k3s1", cluster.KubeVersion);
        // Direct connection: no SSH tunnel; the API is the node's port 6443.
        var host = cluster.Nodes[0].ServerHost!;
        Assert.Equal($"https://{host}:6443", cluster.ApiServer);
        Assert.DoesNotContain(api.Ssh.Forwards, f => f.Host == host);
        Assert.Contains(api.Sessions, s => s.Server == new Uri($"https://{host}:6443"));
        var list = await ApiAssert.Success<List<ClusterResponse>>(await ws.Client.GetAsync(ws.Url(TimeOps.Api.Endpoints.ClusterEndpoints.Group), Ct));
        Assert.Equal([cluster.Id], list.Select(c => c.Id));
    }

    [Fact]
    public async Task Test_ReadsKubeconfigOverSshOnlyOnce()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var host = cluster.Nodes[0].ServerHost!;

        await ApiAssert.Success<ClusterResponse>(await ws.Client.PostAsync(ClusterRequests.ById(ws, cluster.Id) + "/test", null, Ct));
        await ApiAssert.Success<ClusterResponse>(await ws.Client.PostAsync(ClusterRequests.ById(ws, cluster.Id) + "/test", null, Ct));

        Assert.Single(api.Ssh.KubeconfigReads, h => h == host);
        using var scope = api.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<IClusterRepository>().FindAsync(ws.Id, cluster.Id, Ct);
        Assert.NotNull(stored!.KubeconfigCiphertext);
        Assert.DoesNotContain("test-token", stored.KubeconfigCiphertext, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_ServerClusterWithoutStoredKubeconfig_BackfillsOverSsh()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var serverId = await ClusterRequests.K3sServerAsync(ws);
        var clusterId = Guid.Empty;
        using (var scope = api.Services.CreateScope())
        {
            // A cluster created before kubeconfigs were stored.
            var repository = scope.ServiceProvider.GetRequiredService<IClusterRepository>();
            var legacy = new Cluster(ws.Id, "legacy", serverId, "t", DateTime.UtcNow);
            await repository.AddAsync(legacy, Ct);
            await repository.SaveChangesAsync(Ct);
            clusterId = legacy.Id;
        }

        var tested = await ApiAssert.Success<ClusterResponse>(await ws.Client.PostAsync(ClusterRequests.ById(ws, clusterId) + "/test", null, Ct));

        Assert.Equal(ClusterStatus.Ready, tested.Status);
        Assert.StartsWith("https://", tested.ApiServer, StringComparison.Ordinal);
        using var check = api.Services.CreateScope();
        Assert.NotNull((await check.ServiceProvider.GetRequiredService<IClusterRepository>().FindAsync(ws.Id, clusterId, Ct))!.KubeconfigCiphertext);
    }

    [Fact]
    public async Task Test_NodeHostChanged_FollowsTheNewHost_WithoutReadingAgain()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var serverId = cluster.Nodes[0].ServerId;
        var newHost = ServerRequests.NewHost(FakeSshConnector.K3sPrefix);
        using (var scope = api.Services.CreateScope())
        {
            var servers = scope.ServiceProvider.GetRequiredService<IServerRepository>();
            var server = (await servers.FindAsync(ws.Id, serverId, Ct))!;
            server.UpdateConnection(newHost, server.Port, server.Username, server.CredentialId, DateTime.UtcNow);
            await servers.SaveChangesAsync(Ct);
        }
        var reads = api.Ssh.KubeconfigReads.Count;

        var tested = await ApiAssert.Success<ClusterResponse>(await ws.Client.PostAsync(ClusterRequests.ById(ws, cluster.Id) + "/test", null, Ct));

        Assert.Equal($"https://{newHost}:6443", tested.ApiServer);
        Assert.Contains(api.Sessions, s => s.Server == new Uri($"https://{newHost}:6443"));
        Assert.Equal(reads, api.Ssh.KubeconfigReads.Count);
    }

    [Fact]
    public async Task RefreshCredentials_ServerCluster_ReadsAgainAndChecks()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var host = cluster.Nodes[0].ServerHost!;

        var refreshed = await ApiAssert.Success<ClusterResponse>(
            await ws.Client.PostAsync(ClusterRequests.ById(ws, cluster.Id) + "/refresh-credentials", null, Ct));

        Assert.Equal(ClusterStatus.Ready, refreshed.Status);
        Assert.Equal(2, api.Ssh.KubeconfigReads.Count(h => h == host));
    }

    [Fact]
    public async Task RefreshCredentials_SudoFails_IsKubeconfigUnreadable()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await ApiAssert.Success<ClusterResponse>(
            await ClusterRequests.PostFromServerAsync(ws, await ClusterRequests.K3sServerAsync(ws, FakeSshConnector.NoSudoPrefix)));

        await ApiAssert.Error(await ws.Client.PostAsync(ClusterRequests.ById(ws, created.Id) + "/refresh-credentials", null, Ct),
            HttpStatusCode.BadGateway, ClusterErrors.Codes.KubeconfigUnreadable);
    }

    [Fact]
    public async Task RefreshCredentials_ImportedCluster_IsBadRequest_UnknownCluster_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var imported = await ClusterRequests.ImportAsync(ws);

        await ApiAssert.Error(await ws.Client.PostAsync(ClusterRequests.ById(ws, imported.Id) + "/refresh-credentials", null, Ct),
            HttpStatusCode.BadRequest, ClusterErrors.Codes.NotFromServer);
        await ApiAssert.Error(await ws.Client.PostAsync(ClusterRequests.ById(ws, Guid.NewGuid()) + "/refresh-credentials", null, Ct),
            HttpStatusCode.NotFound, ClusterErrors.Codes.NotFound);
    }

    [Fact]
    public async Task CreateFromServer_NoK3s_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var serverId = await ClusterRequests.K3sServerAsync(ws, "web");

        await ApiAssert.Error(await ClusterRequests.PostFromServerAsync(ws, serverId), HttpStatusCode.BadRequest, ClusterErrors.Codes.ServerNotK3s);
    }

    [Fact]
    public async Task CreateFromServer_ServerAlreadyInCluster_IsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var serverId = await ClusterRequests.K3sServerAsync(ws);
        await ApiAssert.Success<ClusterResponse>(await ClusterRequests.PostFromServerAsync(ws, serverId, "a"));

        await ApiAssert.Error(await ClusterRequests.PostFromServerAsync(ws, serverId, "b"), HttpStatusCode.Conflict, ClusterErrors.Codes.ServerInUse);
    }

    [Fact]
    public async Task CreateFromServer_NameTaken_IsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ClusterRequests.CreateAsync(ws, "prod");

        await ApiAssert.Error(await ClusterRequests.PostFromServerAsync(ws, await ClusterRequests.K3sServerAsync(ws), "prod"),
            HttpStatusCode.Conflict, ClusterErrors.Codes.NameTaken);
    }

    [Fact]
    public async Task CreateFromServer_InvalidRequest_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ClusterRequests.PostFromServerAsync(ws, Guid.Empty, ""), HttpStatusCode.BadRequest, TimeOps.Application.Common.CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Test_Reachable_UpdatesVersionAndNodes()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);

        var tested = await ApiAssert.Success<ClusterResponse>(await ws.Client.PostAsync(ClusterRequests.ById(ws, cluster.Id) + "/test", null, Ct));

        Assert.Equal(ClusterStatus.Ready, tested.Status);
        Assert.Equal("v1.37.1+k3s1", tested.KubeVersion);
        Assert.NotNull(tested.LastCheckedAt);
        Assert.NotNull(Assert.Single(tested.Nodes).ServerName);
    }

    [Fact]
    public async Task Test_SudoFails_IsKubeconfigUnreadable()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var serverId = await ClusterRequests.K3sServerAsync(ws, FakeSshConnector.NoSudoPrefix);
        var created = await ApiAssert.Success<ClusterResponse>(await ClusterRequests.PostFromServerAsync(ws, serverId));
        Assert.Equal(ClusterStatus.Unreachable, created.Status);

        var response = await ws.Client.PostAsync(ClusterRequests.ById(ws, created.Id) + "/test", null, Ct);

        var error = await ApiAssert.Error(response, HttpStatusCode.BadGateway, ClusterErrors.Codes.KubeconfigUnreadable);
        Assert.Contains("sudo", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_WithApps_IsConflict_WithoutApps_Deletes()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        using (var scope = api.Services.CreateScope())
        {
            var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
            await apps.AddAsync(new App(ws.Id, cluster.Id, "web", "apps", AppSourceType.Yaml, null, null, null,
                "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: a }", null, false, false, App.DefaultTimeoutSeconds, "t", DateTime.UtcNow), Ct);
            await apps.SaveChangesAsync(Ct);
        }

        await ApiAssert.Error(await ws.Client.DeleteAsync(ClusterRequests.ById(ws, cluster.Id), Ct), HttpStatusCode.Conflict,
            ClusterErrors.Codes.HasApplications);

        var empty = await ClusterRequests.CreateAsync(ws, "empty");
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ClusterRequests.ById(ws, empty.Id), Ct)).StatusCode);
        await ApiAssert.Error(await ws.Client.GetAsync(ClusterRequests.ById(ws, empty.Id), Ct), HttpStatusCode.NotFound, ClusterErrors.Codes.NotFound);
    }

    [Fact]
    public async Task ServerDelete_InCluster_IsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var serverId = cluster.Nodes[0].ServerId;

        await ApiAssert.Error(await ws.Client.DeleteAsync(ServerRequests.ById(ws, serverId), Ct), HttpStatusCode.Conflict,
            ServerErrors.Codes.InCluster);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(ws.Url(TimeOps.Api.Endpoints.ServerEndpoints.Group + TimeOps.Api.Endpoints.ServerEndpoints.DeleteMany), new { ids = new[] { serverId } }, Ct),
            HttpStatusCode.Conflict, ServerErrors.Codes.InCluster);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherWorkspace_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);

        await ApiAssert.Error(await other.Client.GetAsync(ClusterRequests.ById(other, cluster.Id), Ct), HttpStatusCode.NotFound, ClusterErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.PostAsync(ClusterRequests.ById(other, cluster.Id) + "/test", null, Ct), HttpStatusCode.NotFound,
            ClusterErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.DeleteAsync(ClusterRequests.ById(other, cluster.Id), Ct), HttpStatusCode.NotFound,
            ClusterErrors.Codes.NotFound);
        await ApiAssert.Error(await ClusterRequests.PostFromServerAsync(other, cluster.Nodes[0].ServerId), HttpStatusCode.NotFound,
            ServerErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Test_MalformedKubeconfig_IsKubeconfigUnreadable_Not500()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var serverId = await ClusterRequests.K3sServerAsync(ws, FakeSshConnector.BadKubeconfigPrefix);
        var created = await ApiAssert.Success<ClusterResponse>(await ClusterRequests.PostFromServerAsync(ws, serverId));

        await ApiAssert.Error(await ws.Client.PostAsync(ClusterRequests.ById(ws, created.Id) + "/test", null, Ct), HttpStatusCode.BadGateway,
            ClusterErrors.Codes.KubeconfigUnreadable);
    }
}
