using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using AuditActions = TimeOps.Domains.Entities.AuditActions;
using AuditEvent = TimeOps.Domains.Entities.AuditEvent;
using DockerAppRunEntity = TimeOps.Domains.Entities.DockerAppRun;
using DockerHostEntity = TimeOps.Domains.Entities.DockerHost;
using DomainRunStatus = TimeOps.Domains.Entities.RunStatus;
using Server = TimeOps.Domains.Entities.Server;
using ServerFilesystem = TimeOps.Domains.Entities.ServerFilesystem;
using ServerMetrics = TimeOps.Domains.Entities.ServerMetrics;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>A Docker host's overview (daemon facts, disk use by kind, server disk) and build cache removal (<see cref="FakeDockerApi"/>).</summary>
public sealed class DockerHostOverviewTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private const long GiB = 1024L * 1024 * 1024;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string HostUrl(TestWorkspace ws, Guid hostId) =>
        ws.Url(DockerHostOverviewEndpoints.Group.Replace("{hostId:guid}", hostId.ToString()));

    private static async Task<DockerHostOverviewResponse> OverviewAsync(TestWorkspace ws, Guid hostId, bool volumes = false) =>
        await ApiAssert.Success<DockerHostOverviewResponse>(
            await ws.Client.GetAsync($"{HostUrl(ws, hostId)}{DockerHostOverviewEndpoints.Overview}{(volumes ? "?volumes=true" : "")}", Ct));

    private static Task<HttpResponseMessage> PruneAsync(TestWorkspace ws, Guid hostId) =>
        ws.Client.PostAsync($"{HostUrl(ws, hostId)}{DockerHostOverviewEndpoints.BuildCachePrune}", null, Ct);

    private static DockerUsageResponse Kind(DockerHostOverviewResponse overview, string kind) => Assert.Single(overview.Usage, u => u.Kind == kind);

    private async Task<(TestWorkspace Ws, Guid HostId, string HostName)> HostAsync(string prefix = "docker")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostName = ServerRequests.NewHost(prefix);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host.Id, hostName);
    }

    private static async Task<DockerAppResponse> AppliedPostgresAsync(TestWorkspace ws, Guid hostId, string name = "pg")
    {
        var app = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, name, null, null, null, "postgres", new Dictionary<string, string?>(), null), TestJson.Options, Ct));
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{DockerAppEndpoints.Group}/{app.Id}{DockerAppRunEndpoints.AppRuns}"), new StartDockerAppRunRequest(DockerAppRunMode.Apply, null),
            TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{run.Id}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running))
            {
                Assert.Equal(RunStatus.Succeeded, detail.Run.Status);
                return app;
            }
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    /// <summary>Records a monitoring sample with these filesystems on the host's server.</summary>
    private async Task<DateTime> SampleAsync(Guid hostId, params ServerFilesystem[]? filesystems)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        var serverId = await db.Set<DockerHostEntity>().Where(h => h.Id == hostId).Select(h => h.ServerId).SingleAsync(Ct);
        var server = await db.Set<Server>().SingleAsync(s => s.Id == serverId, Ct);
        var sampledAt = DateTime.UtcNow.AddMinutes(-3);
        server.RecordSample(new ServerMetrics(5, 0.1, 0.1, 0.1, GiB, 4 * GiB, 0, 0, 3600, filesystems is { Length: > 0 } ? filesystems : null), sampledAt, null);
        await db.SaveChangesAsync(Ct);
        return sampledAt;
    }

    [Fact]
    public async Task Overview_ReportsDaemonFacts_AndUsageByKind_WithVolumesUnmeasured()
    {
        var (ws, hostId, _) = await HostAsync();
        await AppliedPostgresAsync(ws, hostId);

        var overview = await OverviewAsync(ws, hostId);

        Assert.Equal(FakeDockerApi.ServerVersion, overview.Daemon.Version);
        Assert.Equal(FakeDockerApi.DataRoot, overview.Daemon.DataRoot);
        Assert.Equal(1, overview.Daemon.ContainersRunning);
        Assert.NotNull(overview.AddressPools);
        // The app's image is used, the extra one is not: reclaimable = the unused one.
        Assert.Equal(new DockerUsageResponse(DockerUsageKind.Images, 2, 1, 2 * FakeDockerApi.ImageSize, FakeDockerApi.ImageSize),
            Kind(overview, DockerUsageKind.Images));
        Assert.Equal(new DockerUsageResponse(DockerUsageKind.Containers, 1, 1, FakeDockerApi.ContainerRwSize, 0), Kind(overview, DockerUsageKind.Containers));
        var volumes = Kind(overview, DockerUsageKind.Volumes);
        Assert.True(volumes.Count > 0);
        Assert.Null(volumes.SizeBytes);
        Assert.Null(volumes.ReclaimableBytes);
        Assert.Equal(new DockerUsageResponse(DockerUsageKind.BuildCache, 2, 1, FakeDockerApi.BuildCacheInUse + FakeDockerApi.BuildCacheUnused,
            FakeDockerApi.BuildCacheUnused), Kind(overview, DockerUsageKind.BuildCache));
    }

    [Fact]
    public async Task Overview_WithVolumes_MeasuresThem_AndCountsUnusedAsReclaimable()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);

        var used = Kind(await OverviewAsync(ws, hostId, volumes: true), DockerUsageKind.Volumes);
        Assert.Equal(used.Count, used.Active);
        Assert.Equal(used.Count * FakeDockerApi.VolumeSize, used.SizeBytes);
        Assert.Equal(0, used.ReclaimableBytes);

        Assert.Equal(HttpStatusCode.NoContent,
            (await ws.Client.DeleteAsync(ws.Url($"{DockerContainerEndpoints.Group.Replace("{hostId:guid}", hostId.ToString())}/{app.ComposeProject}-db-1"), Ct))
            .StatusCode);
        var unused = Kind(await OverviewAsync(ws, hostId, volumes: true), DockerUsageKind.Volumes);
        Assert.Equal(0, unused.Active);
        Assert.Equal(unused.SizeBytes, unused.ReclaimableBytes);
    }

    [Fact]
    public async Task Overview_Disk_IsTheLongestMountHoldingTheDataRoot_OrNullWithoutFilesystems()
    {
        var (ws, hostId, _) = await HostAsync();
        await SampleAsync(hostId);
        Assert.Null((await OverviewAsync(ws, hostId)).Disk);

        var sampledAt = await SampleAsync(hostId,
            new ServerFilesystem("/", "/dev/sda1", "ext4", 50 * GiB, 20 * GiB),
            new ServerFilesystem("/var/lib/docker", "/dev/sdb1", "xfs", 200 * GiB, 80 * GiB),
            new ServerFilesystem("/var/lib/dock", "/dev/sdc1", "ext4", 10 * GiB, 1 * GiB));

        var disk = (await OverviewAsync(ws, hostId)).Disk;
        Assert.NotNull(disk);
        Assert.Equal("/var/lib/docker", disk.MountPoint);
        Assert.Equal(200 * GiB, disk.TotalBytes);
        Assert.Equal(sampledAt, disk.SampledAt, TimeSpan.FromSeconds(1));

        await SampleAsync(hostId, new ServerFilesystem("/", "/dev/sda1", "ext4", 50 * GiB, 20 * GiB),
            new ServerFilesystem("/var/lib/dock", "/dev/sdc1", "ext4", 10 * GiB, 1 * GiB));
        Assert.Equal("/", (await OverviewAsync(ws, hostId)).Disk?.MountPoint);
    }

    [Fact]
    public async Task Overview_NoSampledMountHoldsTheDataRoot_HasNoDisk()
    {
        var (ws, hostId, _) = await HostAsync();
        await SampleAsync(hostId, new ServerFilesystem("/data", "/dev/sdb1", "ext4", 50 * GiB, 20 * GiB));

        Assert.Null((await OverviewAsync(ws, hostId)).Disk);
    }

    [Fact]
    public async Task Overview_InfoUnreadable_ReturnsBadGateway()
    {
        var (ws, hostId, _) = await HostAsync(FakeDockerApi.NoInfoPrefix);

        await ApiAssert.Error(await ws.Client.GetAsync($"{HostUrl(ws, hostId)}{DockerHostOverviewEndpoints.Overview}", Ct), HttpStatusCode.BadGateway,
            DockerHostErrors.Codes.Unreachable);
    }

    [Fact]
    public async Task PruneBuildCache_RemovesTheUnused_AuditsIt_ThenHasNothingLeft()
    {
        var (ws, hostId, _) = await HostAsync();

        var pruned = await ApiAssert.Success<DockerBuildCachePruneResponse>(await PruneAsync(ws, hostId));

        Assert.Equal(new DockerBuildCachePruneResponse(1, FakeDockerApi.BuildCacheUnused), pruned);
        Assert.Equal(0, Kind(await OverviewAsync(ws, hostId), DockerUsageKind.BuildCache).ReclaimableBytes);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
            var audit = Assert.Single(await db.Set<AuditEvent>().AsNoTracking()
                .Where(e => e.WorkspaceId == ws.Id && e.Action == AuditActions.DockerBuildCachePrune).ToListAsync(Ct));
            Assert.Equal($"{DockerAudit.HostTargetType}/{hostId}", audit.TargetKey);
        }
        Assert.Equal(new DockerBuildCachePruneResponse(0, 0), await ApiAssert.Success<DockerBuildCachePruneResponse>(await PruneAsync(ws, hostId)));
    }

    [Fact]
    public async Task PruneBuildCache_WhileAnAppRunIsActive_IsRefused()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
            var lease = DateTime.UtcNow.AddHours(1);
            await db.Set<DockerAppRunEntity>().Where(r => r.AppId == app.Id).ExecuteUpdateAsync(r => r
                .SetProperty(x => x.Status, DomainRunStatus.Running)
                .SetProperty(x => x.FinishedAt, (DateTime?)null)
                .SetProperty(x => x.OwnerId, "test")
                .SetProperty(x => x.LeaseExpiresAt, lease), Ct);
        }

        await ApiAssert.Error(await PruneAsync(ws, hostId), HttpStatusCode.Conflict, DockerAppErrors.Codes.HostBusy);
        Assert.False(api.DockerApi.PrunedBuildCache.ContainsKey(hostName));
    }

    [Fact]
    public async Task HostOfAnotherWorkspace_ReturnsNotFound()
    {
        var (_, hostId, _) = await HostAsync();
        var other = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await other.Client.GetAsync($"{HostUrl(other, hostId)}{DockerHostOverviewEndpoints.Overview}", Ct), HttpStatusCode.NotFound,
            DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await PruneAsync(other, hostId), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
    }
}
