using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Docker;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using AuditActions = TimeOps.Domains.Entities.AuditActions;
using AuditEvent = TimeOps.Domains.Entities.AuditEvent;
using DomainRunStatus = TimeOps.Domains.Entities.RunStatus;
using DockerAppRunEntity = TimeOps.Domains.Entities.DockerAppRun;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>
/// The Docker host pages (containers, images) and an application's start / stop / restart, read and changed through the
/// Docker API (<see cref="FakeDockerApi"/>).
/// </summary>
public sealed class DockerHostObjectTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string HostUrl(TestWorkspace ws, Guid hostId, string group) => ws.Url(group.Replace("{hostId:guid}", hostId.ToString()));
    private static string ContainersUrl(TestWorkspace ws, Guid hostId) => HostUrl(ws, hostId, DockerContainerEndpoints.Group);
    private static string ImagesUrl(TestWorkspace ws, Guid hostId) => HostUrl(ws, hostId, DockerImageEndpoints.Group);
    private static string NetworksUrl(TestWorkspace ws, Guid hostId) => HostUrl(ws, hostId, DockerNetworkEndpoints.Group);
    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");

    private async Task<(TestWorkspace Ws, Guid HostId, string HostName)> HostAsync(string prefix = "docker")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostName = ServerRequests.NewHost(prefix);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host.Id, hostName);
    }

    private static async Task<DockerAppResponse> CreatePostgresAsync(TestWorkspace ws, Guid hostId, string name = "pg") =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, name, null, null, null, "postgres", new Dictionary<string, string?>(), null), TestJson.Options, Ct));

    private static async Task<DockerAppResponse> AppliedPostgresAsync(TestWorkspace ws, Guid hostId, string name = "pg")
    {
        var app = await CreatePostgresAsync(ws, hostId, name);
        Assert.Equal(RunStatus.Succeeded, (await RunAsync(ws, app.Id, DockerAppRunMode.Apply)).Run.Status);
        return app;
    }

    private static async Task<DockerAppRunDetailResponse> RunAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode)
    {
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(mode, null), TestJson.Options, Ct));
        return await WaitRunAsync(ws, run.Id);
    }

    private static async Task<DockerAppRunDetailResponse> WaitRunAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{runId}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static Task<HttpResponseMessage> ActAsync(TestWorkspace ws, Guid hostId, DockerContainerAction action, params string[] containers) =>
        ws.Client.PostAsJsonAsync($"{ContainersUrl(ws, hostId)}{DockerContainerEndpoints.Actions}",
            new DockerContainerActionRequest(action, containers), TestJson.Options, Ct);

    private static async Task<DockerHostContainerResponse> ContainerAsync(TestWorkspace ws, Guid hostId, string name) =>
        Assert.Single((await ApiAssert.Success<DockerHostContainerListResponse>(await ws.Client.GetAsync(ContainersUrl(ws, hostId), Ct))).Items,
            c => c.Name == name);

    private async Task<List<AuditEvent>> AuditAsync(Guid workspaceId, string targetKey)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        return await db.Set<AuditEvent>().AsNoTracking().Where(e => e.WorkspaceId == workspaceId && e.TargetKey == targetKey)
            .OrderBy(e => e.OccurredAt).ToListAsync(Ct);
    }

    /// <summary>Puts the application's last run back to running with a long lease: the worker only claims queued runs.</summary>
    private async Task HoldRunActiveAsync(Guid appId)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        var lease = DateTime.UtcNow.AddHours(1);
        await db.Set<DockerAppRunEntity>().Where(r => r.AppId == appId).ExecuteUpdateAsync(r => r
            .SetProperty(x => x.Status, DomainRunStatus.Running)
            .SetProperty(x => x.FinishedAt, (DateTime?)null)
            .SetProperty(x => x.OwnerId, "test")
            .SetProperty(x => x.LeaseExpiresAt, lease), Ct);
    }

    [Fact]
    public async Task Containers_List_ShowsEveryContainerWithItsOwner()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        api.Docker.StartInstance(hostName);

        var pg = await ContainerAsync(ws, hostId, $"{app.ComposeProject}-db-1");
        Assert.Equal(("running", "postgres:18-alpine", FakeDockerApi.ImageId("postgres:18-alpine")), (pg.State, pg.Image, pg.ImageId));
        Assert.Equal(new DockerManagedBy(DockerManagedKind.App, app.Id, "pg", app.ComposeProject), pg.ManagedBy);
        Assert.Equal((app.ComposeProject, "db"), (pg.Project, pg.Service));
        Assert.Equal(DockerManagedKind.Instance, (await ContainerAsync(ws, hostId, "timeops-timeops-1")).ManagedBy.Kind);
    }

    [Fact]
    public async Task Act_StopThenStart_ChangesTheState_AndAuditsEachAction()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);

        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(ws, hostId, DockerContainerAction.Stop, $"{app.ComposeProject}-db-1")).StatusCode);
        Assert.Equal("exited", (await ContainerAsync(ws, hostId, $"{app.ComposeProject}-db-1")).State);
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(ws, hostId, DockerContainerAction.Stop, $"{app.ComposeProject}-db-1")).StatusCode); // already stopped
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(ws, hostId, DockerContainerAction.Start, $"{app.ComposeProject}-db-1")).StatusCode);

        Assert.Equal("running", (await ContainerAsync(ws, hostId, $"{app.ComposeProject}-db-1")).State);
        Assert.Equal(["stop", "start"], api.DockerApi.ContainerActions.Where(a => a.Host == hostName).Select(a => a.Action));
        var audits = await AuditAsync(ws.Id, $"{DockerAudit.ContainerTargetType}/{hostId}/{app.ComposeProject}-db-1");
        Assert.Equal([AuditActions.DockerContainerStop, AuditActions.DockerContainerStop, AuditActions.DockerContainerStart],
            audits.Select(a => a.Action));
    }

    [Fact]
    public async Task Act_TimeOpsItself_IsProtected_AndNothingHappens()
    {
        var (ws, hostId, hostName) = await HostAsync();
        api.Docker.StartInstance(hostName);

        await ApiAssert.Error(await ActAsync(ws, hostId, DockerContainerAction.Stop, "timeops-timeops-1"), HttpStatusCode.Conflict,
            DockerContainerErrors.Codes.Protected);
        await ApiAssert.Error(await ws.Client.DeleteAsync($"{ContainersUrl(ws, hostId)}/timeops-timeops-1", Ct), HttpStatusCode.Conflict,
            DockerContainerErrors.Codes.Protected);
        Assert.DoesNotContain(api.DockerApi.ContainerActions, a => a.Host == hostName);
    }

    [Fact]
    public async Task Act_ContainerOfAnAppWithAnActiveRun_IsRefused()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        await HoldRunActiveAsync(app.Id);

        await ApiAssert.Error(await ActAsync(ws, hostId, DockerContainerAction.Restart, $"{app.ComposeProject}-db-1"), HttpStatusCode.Conflict,
            DockerAppErrors.Codes.RunActive);
        await ApiAssert.Error(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/restart", null, Ct), HttpStatusCode.Conflict,
            DockerAppErrors.Codes.RunActive);
    }

    private static Task<HttpResponseMessage> DeleteContainerAsync(TestWorkspace ws, Guid hostId, string name) =>
        ws.Client.DeleteAsync($"{ContainersUrl(ws, hostId)}/{name}", Ct);

    [Fact]
    public async Task ActAndDelete_UnknownContainer_ReturnNotFound()
    {
        var (ws, hostId, _) = await HostAsync();

        await ApiAssert.Error(await ActAsync(ws, hostId, DockerContainerAction.Start, "nope-1"), HttpStatusCode.NotFound,
            DockerContainerErrors.Codes.NotFound);
        await ApiAssert.Error(await DeleteContainerAsync(ws, hostId, "nope-1"), HttpStatusCode.NotFound, DockerContainerErrors.Codes.NotFound);
    }

    [Fact]
    public async Task ActAndDelete_BadNames_ReturnBadRequest()
    {
        var (ws, hostId, _) = await HostAsync();

        await ApiAssert.Error(await ActAsync(ws, hostId, DockerContainerAction.Start, "-bad"), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ActAsync(ws, hostId, DockerContainerAction.Start), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await DeleteContainerAsync(ws, hostId, "-bad"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task HostOfAnotherWorkspace_EveryEndpoint_ReturnsNotFound()
    {
        var (_, hostId, _) = await HostAsync();
        var other = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await other.Client.GetAsync(ContainersUrl(other, hostId), Ct), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await ActAsync(other, hostId, DockerContainerAction.Start, "pg-db-1"), HttpStatusCode.NotFound,
            DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await DeleteContainerAsync(other, hostId, "pg-db-1"), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.GetAsync(ImagesUrl(other, hostId), Ct), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.DeleteAsync($"{ImagesUrl(other, hostId)}/{FakeDockerApi.ImageId(FakeDockerApi.UnusedImage)}", Ct),
            HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.PostAsync($"{ImagesUrl(other, hostId)}{DockerImageEndpoints.Prune}", null, Ct),
            HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.GetAsync($"{ContainersUrl(other, hostId)}/pg-db-1", Ct), HttpStatusCode.NotFound,
            DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.GetAsync(NetworksUrl(other, hostId), Ct), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await DeleteNetworkAsync(other, hostId, FakeDockerApi.NetworkId("bridge")), HttpStatusCode.NotFound,
            DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await PruneNetworksAsync(other, hostId), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
    }

    private static Task<HttpResponseMessage> DeleteNetworkAsync(TestWorkspace ws, Guid hostId, string id) =>
        ws.Client.DeleteAsync($"{NetworksUrl(ws, hostId)}/{id}", Ct);

    private static Task<HttpResponseMessage> PruneNetworksAsync(TestWorkspace ws, Guid hostId) =>
        ws.Client.PostAsync($"{NetworksUrl(ws, hostId)}{DockerNetworkEndpoints.Prune}", null, Ct);

    private static async Task<DockerHostNetworkListResponse> NetworksAsync(TestWorkspace ws, Guid hostId) =>
        await ApiAssert.Success<DockerHostNetworkListResponse>(await ws.Client.GetAsync(NetworksUrl(ws, hostId), Ct));

    /// <summary>A network no container uses, made on the host by hand.</summary>
    private void SeedNetwork(string hostName, string network) => api.DockerApi.Networks[(hostName, network)] = [];

    [Fact]
    public async Task Networks_List_FlagsUnusedAndProtected_AndCountsTheBuiltInAddressPools()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        SeedNetwork(hostName, "orphan");

        var list = await NetworksAsync(ws, hostId);

        Assert.Equal((true, false), Flags(list, "orphan"));
        Assert.Equal((false, true), Flags(list, "bridge"));
        Assert.Equal((false, true), Flags(list, DockerNetworks.Shared));
        Assert.Equal((false, false), Flags(list, $"{app.ComposeProject}_default"));
        Assert.Equal(new DockerAddressPoolsResponse(false, 31, list.Items.Count(n => n.Subnets.Count > 0)), list.AddressPools);
    }

    private static (bool Unused, bool Protected) Flags(DockerHostNetworkListResponse list, string name)
    {
        var network = Assert.Single(list.Items, n => n.Name == name);
        return (network.Unused, network.Protected);
    }

    [Fact]
    public async Task Networks_List_ConfiguredPools_AreCounted_UnreadableInfo_HidesThemOnly()
    {
        var (pools, poolsHost, _) = await HostAsync(FakeDockerApi.PoolsPrefix);
        Assert.Equal(new DockerAddressPoolsResponse(true, 256, 0), (await NetworksAsync(pools, poolsHost)).AddressPools);

        var (ws, hostId, _) = await HostAsync(FakeDockerApi.NoInfoPrefix);
        var list = await NetworksAsync(ws, hostId);
        Assert.Null(list.AddressPools);
        Assert.Contains(list.Items, n => n.Name == "bridge");
    }

    [Fact]
    public async Task DeleteNetwork_Unused_RemovesIt_AndAuditsIt()
    {
        var (ws, hostId, hostName) = await HostAsync();
        SeedNetwork(hostName, "orphan");

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteNetworkAsync(ws, hostId, FakeDockerApi.NetworkId("orphan"))).StatusCode);

        Assert.DoesNotContain((await NetworksAsync(ws, hostId)).Items, n => n.Name == "orphan");
        var audit = Assert.Single(await AuditAsync(ws.Id, $"{DockerAudit.NetworkTargetType}/{hostId}/orphan"));
        Assert.Equal(AuditActions.DockerNetworkDelete, audit.Action);
    }

    [Fact]
    public async Task DeleteNetwork_ProtectedOrInUse_IsRefused()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        SeedNetwork(hostName, "attached-meanwhile");
        api.DockerApi.BusyNetworks[(hostName, "attached-meanwhile")] = true;

        await ApiAssert.Error(await DeleteNetworkAsync(ws, hostId, FakeDockerApi.NetworkId("bridge")), HttpStatusCode.Conflict,
            DockerNetworkErrors.Codes.Protected);
        await ApiAssert.Error(await DeleteNetworkAsync(ws, hostId, FakeDockerApi.NetworkId(DockerNetworks.Shared)), HttpStatusCode.Conflict,
            DockerNetworkErrors.Codes.Protected);
        var inUse = await ApiAssert.Error(await DeleteNetworkAsync(ws, hostId, FakeDockerApi.NetworkId($"{app.ComposeProject}_default")),
            HttpStatusCode.Conflict, DockerNetworkErrors.Codes.InUse);
        Assert.Contains($"{app.ComposeProject}-db-1", inUse.Message, StringComparison.Ordinal);
        await ApiAssert.Error(await DeleteNetworkAsync(ws, hostId, FakeDockerApi.NetworkId("attached-meanwhile")), HttpStatusCode.Conflict,
            DockerNetworkErrors.Codes.InUse);
        Assert.Empty(api.DockerApi.RemovedNetworks.Keys.Where(k => k.Host == hostName));
    }

    [Fact]
    public async Task DeleteNetwork_UnknownOrBadId_ReturnsNotFoundOrBadRequest()
    {
        var (ws, hostId, _) = await HostAsync();

        await ApiAssert.Error(await DeleteNetworkAsync(ws, hostId, FakeDockerApi.NetworkId("nope")), HttpStatusCode.NotFound,
            DockerNetworkErrors.Codes.NotFound);
        await ApiAssert.Error(await DeleteNetworkAsync(ws, hostId, "not-an-id"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task NetworkChanges_WhileAnAppRunIsActive_AreRefused()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        SeedNetwork(hostName, "orphan");
        await HoldRunActiveAsync(app.Id);

        await ApiAssert.Error(await DeleteNetworkAsync(ws, hostId, FakeDockerApi.NetworkId("orphan")), HttpStatusCode.Conflict,
            DockerAppErrors.Codes.HostBusy);
        await ApiAssert.Error(await PruneNetworksAsync(ws, hostId), HttpStatusCode.Conflict, DockerAppErrors.Codes.HostBusy);
        Assert.Empty(api.DockerApi.RemovedNetworks.Keys.Where(k => k.Host == hostName));
    }

    [Fact]
    public async Task PruneNetworks_RemovesOnlyTheUnused_AuditsEach_ThenHasNothingLeft()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        var other = await AppliedPostgresAsync(ws, hostId, "pg2");
        SeedNetwork(hostName, "orphan-a");
        SeedNetwork(hostName, "orphan-b");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteContainerAsync(ws, hostId, $"{other.ComposeProject}-db-1")).StatusCode);

        var pruned = await ApiAssert.Success<DockerNetworkPruneResponse>(await PruneNetworksAsync(ws, hostId));

        Assert.Equal(["orphan-a", "orphan-b", $"{other.ComposeProject}_default"], pruned.Deleted.Order(StringComparer.Ordinal));
        var left = await NetworksAsync(ws, hostId);
        Assert.Contains(left.Items, n => n.Name == $"{app.ComposeProject}_default");
        Assert.Contains(left.Items, n => n.Name == DockerNetworks.Shared);
        Assert.Contains(left.Items, n => n.Name == "bridge");
        Assert.DoesNotContain(left.Items, n => n.Unused);
        Assert.Single(await AuditAsync(ws.Id, $"{DockerAudit.NetworkTargetType}/{hostId}/orphan-a"));
        Assert.Empty((await ApiAssert.Success<DockerNetworkPruneResponse>(await PruneNetworksAsync(ws, hostId))).Deleted);
    }

    [Fact]
    public async Task Container_Get_ReturnsItsDetails_WithoutEnvironmentCommandOrHealthOutput()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        var name = $"{app.ComposeProject}-db-1";

        var response = await ws.Client.GetAsync($"{ContainersUrl(ws, hostId)}/{name}", Ct);
        var raw = await response.Content.ReadAsStringAsync(Ct);
        var detail = await ApiAssert.Success<DockerContainerDetailResponse>(response);

        Assert.DoesNotContain(FakeDockerApi.LeakedSecret, raw, StringComparison.Ordinal);
        Assert.Equal((name, "postgres:18-alpine", FakeDockerApi.ImageId("postgres:18-alpine"), "running", (int?)null),
            (detail.Name, detail.Image, detail.ImageId, detail.State, detail.ExitCode));
        Assert.Equal(new DockerRestartPolicyResponse("unless-stopped", 0), detail.RestartPolicy);
        Assert.Equal(new DockerContainerHealthResponse("healthy", 0), detail.Health);
        Assert.Equal((FakeDockerApi.MemoryLimit, (long?)null), (detail.MemoryLimitBytes, detail.NanoCpus));
        Assert.Equal(new DateTime(2026, 12, 8, 7, 0, 1, DateTimeKind.Utc), detail.StartedAt);
        Assert.Equal(DateTimeKind.Utc, detail.CreatedAt!.Value.Kind);
        Assert.Null(detail.FinishedAt); // Docker's zero time
        Assert.Equal([new DockerPortResponse("0.0.0.0", 8080, 80, "tcp"), new DockerPortResponse("", null, 443, "tcp")], detail.Ports);
        Assert.Contains(detail.Mounts, m => m.Type == "volume" && m.Name is not null && !m.ReadOnly);
        Assert.Contains(detail.Networks, n => n.Name == $"{app.ComposeProject}_default" && n.IpAddress == FakeDockerApi.ContainerIp);
        Assert.Equal((app.ComposeProject, "db"), (detail.Project, detail.Service));
        Assert.Equal(new DockerManagedBy(DockerManagedKind.App, app.Id, "pg", app.ComposeProject), detail.ManagedBy);
        Assert.Equal(app.ComposeProject, detail.Labels["com.docker.compose.project"]);
    }

    [Fact]
    public async Task Container_Get_Stopped_ReportsItsExitCode()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        var name = $"{app.ComposeProject}-db-1";
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(ws, hostId, DockerContainerAction.Stop, name)).StatusCode);

        var detail = await ApiAssert.Success<DockerContainerDetailResponse>(await ws.Client.GetAsync($"{ContainersUrl(ws, hostId)}/{name}", Ct));

        Assert.Equal(("exited", (int?)137), (detail.State, detail.ExitCode));
    }

    [Fact]
    public async Task Container_Get_UnknownOrBadName_ReturnsNotFoundOrBadRequest()
    {
        var (ws, hostId, _) = await HostAsync();

        await ApiAssert.Error(await ws.Client.GetAsync($"{ContainersUrl(ws, hostId)}/nope-1", Ct), HttpStatusCode.NotFound,
            DockerContainerErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.GetAsync($"{ContainersUrl(ws, hostId)}/-bad", Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Networks_List_ShowsOwnersAndAttachedContainers()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);

        var networks = (await ApiAssert.Success<DockerHostNetworkListResponse>(await ws.Client.GetAsync(NetworksUrl(ws, hostId), Ct))).Items;

        Assert.Equal(networks.Select(n => n.Name).Order(StringComparer.Ordinal), networks.Select(n => n.Name));
        Assert.Equal(DockerManagedKind.Docker, Assert.Single(networks, n => n.Name == "bridge").ManagedBy.Kind);
        var shared = Assert.Single(networks, n => n.Name == "timeops-network");
        Assert.Equal(DockerManagedKind.Instance, shared.ManagedBy.Kind);
        var own = Assert.Single(networks, n => n.Name == $"{app.ComposeProject}_default");
        Assert.Equal(new DockerManagedBy(DockerManagedKind.App, app.Id, "pg", app.ComposeProject), own.ManagedBy);
        Assert.Equal([new DockerNetworkMemberResponse($"{app.ComposeProject}-db-1", FakeDockerApi.ContainerIp)], own.Containers);
        Assert.Equal(["172.18.0.0/16"], own.Subnets);
        Assert.Empty(Assert.Single(networks, n => n.Name == "none").Subnets);
    }

    [Fact]
    public async Task Delete_ContainerOfAnAppWithAnActiveRun_IsRefused()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        await HoldRunActiveAsync(app.Id);

        await ApiAssert.Error(await DeleteContainerAsync(ws, hostId, $"{app.ComposeProject}-db-1"), HttpStatusCode.Conflict, DockerAppErrors.Codes.RunActive);
        Assert.DoesNotContain(api.DockerApi.ContainerActions, a => a.Host == hostName);
    }

    /// <summary>A container may start from the image between the check and the removal: Docker's own 409 is in use too.</summary>
    [Fact]
    public async Task DeleteImage_DockerAnswersConflict_IsInUse()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var unused = FakeDockerApi.ImageId(FakeDockerApi.UnusedImage);
        api.DockerApi.ConflictingImages[(hostName, unused)] = true;

        await ApiAssert.Error(await ws.Client.DeleteAsync($"{ImagesUrl(ws, hostId)}/{unused}", Ct), HttpStatusCode.Conflict,
            DockerImageErrors.Codes.InUse);
        Assert.False(api.DockerApi.RemovedImages.ContainsKey((hostName, unused)));
    }

    [Fact]
    public async Task DeleteContainer_RemovesIt_AndAuditsIt_ThenTheAppShowsNoContainers()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);

        var response = await ws.Client.DeleteAsync($"{ContainersUrl(ws, hostId)}/{app.ComposeProject}-db-1", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains((hostName, $"{app.ComposeProject}-db-1", "delete"), api.DockerApi.ContainerActions);
        Assert.DoesNotContain((await ApiAssert.Success<DockerHostContainerListResponse>(await ws.Client.GetAsync(ContainersUrl(ws, hostId), Ct))).Items,
            c => c.Name == $"{app.ComposeProject}-db-1");
        Assert.Equal(AuditActions.DockerContainerDelete,
            Assert.Single(await AuditAsync(ws.Id, $"{DockerAudit.ContainerTargetType}/{hostId}/{app.ComposeProject}-db-1")).Action);
        await ApiAssert.Error(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/start", null, Ct), HttpStatusCode.Conflict,
            DockerAppErrors.Codes.NoContainers);
    }

    [Fact]
    public async Task Images_List_ShowsTheContainersUsingEach()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);

        var images = (await ApiAssert.Success<DockerImageListResponse>(await ws.Client.GetAsync(ImagesUrl(ws, hostId), Ct))).Items;

        var postgres = Assert.Single(images, i => i.Tags.Contains("postgres:18-alpine"));
        Assert.Equal((FakeDockerApi.ImageId("postgres:18-alpine"), FakeDockerApi.ImageSize), (postgres.Id, postgres.SizeBytes));
        Assert.Equal([$"{app.ComposeProject}-db-1"], postgres.Containers);
        Assert.Empty(Assert.Single(images, i => i.Tags.Contains(FakeDockerApi.UnusedImage)).Containers);
        Assert.Empty(postgres.Labels); // the daemon answers null for an image without labels
        Assert.Equal(FakeDockerApi.UnusedImageLabels, Assert.Single(images, i => i.Tags.Contains(FakeDockerApi.UnusedImage)).Labels);
    }

    [Fact]
    public async Task DeleteImage_Used_IsInUse_Unused_IsRemovedAndAudited()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        var used = FakeDockerApi.ImageId("postgres:18-alpine");
        var unused = FakeDockerApi.ImageId(FakeDockerApi.UnusedImage);

        var error = await ApiAssert.Error(await ws.Client.DeleteAsync($"{ImagesUrl(ws, hostId)}/{used}", Ct), HttpStatusCode.Conflict,
            DockerImageErrors.Codes.InUse);
        Assert.Contains($"{app.ComposeProject}-db-1", error.Message, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync($"{ImagesUrl(ws, hostId)}/{unused}", Ct)).StatusCode);

        Assert.True(api.DockerApi.RemovedImages.ContainsKey((hostName, unused)));
        Assert.False(api.DockerApi.RemovedImages.ContainsKey((hostName, used)));
        Assert.Equal(AuditActions.DockerImageDelete, Assert.Single(await AuditAsync(ws.Id, $"{DockerAudit.ImageTargetType}/{hostId}/{unused}")).Action);
        await ApiAssert.Error(await ws.Client.DeleteAsync($"{ImagesUrl(ws, hostId)}/{unused}", Ct), HttpStatusCode.NotFound,
            DockerImageErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.DeleteAsync($"{ImagesUrl(ws, hostId)}/nginx", Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task GetImage_ShowsItsDetails_NeverItsEnvironmentOrCommand()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        var id = FakeDockerApi.ImageId("postgres:18-alpine");

        var response = await ws.Client.GetAsync($"{ImagesUrl(ws, hostId)}/{id}", Ct);
        var raw = await response.Content.ReadAsStringAsync(Ct);
        var image = await ApiAssert.Success<DockerImageDetailResponse>(response);

        Assert.Equal((id, "amd64", "linux", 2), (image.Id, image.Architecture, image.Os, image.Layers));
        Assert.Equal(["postgres:18-alpine"], image.Tags);
        Assert.Equal(["80/tcp"], image.ExposedPorts);
        Assert.Equal(("/app", (string?)null), (image.WorkingDirectory, image.User));
        Assert.Equal([$"{app.ComposeProject}-db-1"], image.Containers);
        Assert.Equal(new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc), image.CreatedAt?.AddTicks(-(image.CreatedAt.Value.Ticks % TimeSpan.TicksPerSecond)));
        Assert.DoesNotContain("do-not-show", raw, StringComparison.Ordinal);
        await ApiAssert.Error(await ws.Client.GetAsync($"{ImagesUrl(ws, hostId)}/{FakeDockerApi.ImageId("missing:1")}", Ct), HttpStatusCode.NotFound,
            DockerImageErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.GetAsync($"{ImagesUrl(ws, hostId)}/nginx", Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task ImageTags_AddThenRemove_AreAudited_AndTheLastTagIsRefused()
    {
        var (ws, hostId, _) = await HostAsync();
        var id = FakeDockerApi.ImageId(FakeDockerApi.UnusedImage);
        var tagsUrl = $"{ImagesUrl(ws, hostId)}/{id}/tags";

        var tagged = await ApiAssert.Success<DockerImageDetailResponse>(
            await ws.Client.PostAsJsonAsync(tagsUrl, new DockerImageTagRequest("registry.example.com:5000/shop/web:prod"), TestJson.Options, Ct));
        Assert.Equal([FakeDockerApi.UnusedImage, "registry.example.com:5000/shop/web:prod"], tagged.Tags);
        var listed = (await ApiAssert.Success<DockerImageListResponse>(await ws.Client.GetAsync(ImagesUrl(ws, hostId), Ct))).Items;
        Assert.Contains("registry.example.com:5000/shop/web:prod", Assert.Single(listed, i => i.Id == id).Tags);

        // The image's own name goes; the added tag stays (and is then the last one).
        var untagged = await ApiAssert.Success<DockerImageDetailResponse>(
            await ws.Client.DeleteAsync($"{tagsUrl}?reference={Uri.EscapeDataString(FakeDockerApi.UnusedImage)}", Ct));
        Assert.Equal(["registry.example.com:5000/shop/web:prod"], untagged.Tags);
        await ApiAssert.Error(await ws.Client.DeleteAsync($"{tagsUrl}?reference={Uri.EscapeDataString("registry.example.com:5000/shop/web:prod")}", Ct),
            HttpStatusCode.Conflict, DockerImageErrors.Codes.LastTag);
        await ApiAssert.Error(await ws.Client.DeleteAsync($"{tagsUrl}?reference={Uri.EscapeDataString("shop/web:other")}", Ct),
            HttpStatusCode.NotFound, DockerImageErrors.Codes.TagNotFound);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(tagsUrl, new DockerImageTagRequest("Shop/Web:prod"), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(tagsUrl, new DockerImageTagRequest("shop/web"), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync($"{ImagesUrl(ws, hostId)}/{FakeDockerApi.ImageId("missing:1")}/tags",
            new DockerImageTagRequest("shop/web:prod"), TestJson.Options, Ct), HttpStatusCode.NotFound, DockerImageErrors.Codes.NotFound);

        var audit = await AuditAsync(ws.Id, $"{DockerAudit.ImageTargetType}/{hostId}/{id}");
        Assert.Equal([AuditActions.DockerImageTag, AuditActions.DockerImageUntag], audit.Select(e => e.Action).Order(StringComparer.Ordinal));
        Assert.Equal(FakeDockerApi.UnusedImage, audit.Single(e => e.Action == AuditActions.DockerImageUntag).TargetName);
    }

    [Fact]
    public async Task PruneImages_RemovesOnlyUnusedOnes_AndReportsTheSpace()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);

        var pruned = await ApiAssert.Success<DockerImagePruneResponse>(
            await ws.Client.PostAsync($"{ImagesUrl(ws, hostId)}{DockerImageEndpoints.Prune}", null, Ct));

        Assert.Equal((1, FakeDockerApi.ImageSize), (pruned.Deleted, pruned.ReclaimedBytes));
        Assert.True(api.DockerApi.RemovedImages.ContainsKey((hostName, FakeDockerApi.ImageId(FakeDockerApi.UnusedImage))));
        Assert.Equal(AuditActions.DockerImagePrune, Assert.Single(await AuditAsync(ws.Id, $"{DockerAudit.HostTargetType}/{hostId}")).Action);
    }

    [Fact]
    public async Task App_StopStartRestart_ActOnItsContainers_AndReadThemAgain()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);

        var stopped = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/stop", null, Ct));
        Assert.Equal("exited", Assert.Single(stopped.Containers).State);
        var started = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/start", null, Ct));
        Assert.Equal("running", Assert.Single(started.Containers).State);
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/restart", null, Ct));

        // Restart = stop all, then start all.
        Assert.Equal(["stop", "start", "stop", "start"], api.DockerApi.ContainerActions.Where(a => a.Host == hostName).Select(a => a.Action));
    }

    [Fact]
    public async Task AppControl_NotAppliedOrSystemOrUnknown_IsRefused()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await CreatePostgresAsync(ws, hostId);
        await ApiAssert.Error(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/start", null, Ct), HttpStatusCode.Conflict,
            DockerAppErrors.Codes.NoContainers);

        var installed = await ApiAssert.Success<DockerProxyInstallResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{DockerHostEndpoints.Group}/{hostId}{DockerProxyEndpoints.Proxy}"), new InstallDockerProxyRequest("ops@example.com", true, null),
            TestJson.Options, Ct));
        await WaitRunAsync(ws, installed.RunId);
        await ApiAssert.Error(await ws.Client.PostAsync($"{AppUrl(ws, installed.AppId)}/stop", null, Ct), HttpStatusCode.Conflict,
            DockerAppErrors.Codes.System);
        await ApiAssert.Error(await ws.Client.PostAsync($"{AppUrl(ws, Guid.NewGuid())}/stop", null, Ct), HttpStatusCode.NotFound,
            DockerAppErrors.Codes.NotFound);
    }

    [Fact]
    public async Task List_HostUnreachable_ReturnsBadGateway()
    {
        var (ws, hostId, _) = await HostAsync(FakeDockerApi.OldApiPrefix);

        await ApiAssert.Error(await ws.Client.GetAsync(ContainersUrl(ws, hostId), Ct), HttpStatusCode.BadGateway, DockerHostErrors.Codes.Unreachable);
        await ApiAssert.Error(await ws.Client.GetAsync(ImagesUrl(ws, hostId), Ct), HttpStatusCode.BadGateway, DockerHostErrors.Codes.Unreachable);
        await ApiAssert.Error(await ws.Client.PostAsync($"{ImagesUrl(ws, hostId)}{DockerImageEndpoints.Prune}", null, Ct), HttpStatusCode.BadGateway,
            DockerHostErrors.Codes.Unreachable);
    }

    [Theory]
    [InlineData("services:\n  web:\n    depends_on: [db]\n  db: {}\n", "db,web")]
    [InlineData("services:\n  app:\n    depends_on:\n      cache: {condition: service_started}\n      db: {condition: service_healthy}\n  cache: {}\n  db: {}\n", "cache,db,app")]
    [InlineData("services:\n  b: {}\n  a: {}\n", "a,b")]
    [InlineData("services:\n  a:\n    depends_on: [b]\n  b:\n    depends_on: [a]\n", "a,b")]
    [InlineData("not: [valid", "")]
    public void ComposeOrder_StartsDependenciesFirst(string compose, string expected) =>
        Assert.Equal(expected, string.Join(',', ComposeOrder.StartOrder(compose)));
}
