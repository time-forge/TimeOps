using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using AuditActions = TimeOps.Domains.Entities.AuditActions;
using AuditCategory = TimeOps.Domains.Entities.AuditCategory;
using AuditEvent = TimeOps.Domains.Entities.AuditEvent;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>The Volumes tab: a compose project's volumes read from the daemon (Docker API), and the guarded delete.</summary>
public sealed class DockerVolumeTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");

    private static string VolumesUrl(TestWorkspace ws, Guid hostId) => ws.Url(DockerVolumeEndpoints.Group.Replace("{hostId:guid}", hostId.ToString()));

    private async Task<(TestWorkspace Ws, Guid HostId, string HostName)> HostAsync(string prefix = "docker")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostName = ServerRequests.NewHost(prefix);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host.Id, hostName);
    }

    /// <summary>A PostgreSQL template app named <c>pg</c>, applied (volume <c>pg_data</c> on <c>/var/lib/postgresql</c>).</summary>
    private static async Task<DockerAppResponse> AppliedPostgresAsync(TestWorkspace ws, Guid hostId)
    {
        var app = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, "pg", null, null, null, "postgres", new Dictionary<string, string?>(), null), TestJson.Options, Ct));
        Assert.Equal(RunStatus.Succeeded, (await RunAsync(ws, app.Id, DockerAppRunMode.Apply)).Run.Status);
        return app;
    }

    private static async Task<DockerAppRunDetailResponse> RunAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode)
    {
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(mode, null), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{run.Id}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static Task<HttpResponseMessage> ListAsync(TestWorkspace ws, Guid hostId, string project, bool sizes = false) =>
        ws.Client.GetAsync($"{VolumesUrl(ws, hostId)}?project={project}{(sizes ? "&sizes=true" : "")}", Ct);

    private static Task<HttpResponseMessage> DeleteAsync(TestWorkspace ws, Guid hostId, string volume) =>
        ws.Client.DeleteAsync($"{VolumesUrl(ws, hostId)}/{volume}", Ct);

    private async Task<List<AuditEvent>> AuditAsync(Guid workspaceId, string targetKey)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        return await db.Set<AuditEvent>().AsNoTracking().Where(e => e.WorkspaceId == workspaceId && e.TargetKey == targetKey).ToListAsync(Ct);
    }

    [Fact]
    public async Task List_RunningApp_ShowsItsVolumeAndWhereItIsMounted_NotDeletable()
    {
        var (ws, hostId, _) = await HostAsync();
        await AppliedPostgresAsync(ws, hostId);

        var list = await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "pg"));

        var volume = Assert.Single(list.Volumes);
        Assert.Equal(("pg_data", "data", "local", "/var/lib/docker/volumes/pg_data/_data"), (volume.Name, volume.Volume, volume.Driver, volume.Mountpoint));
        Assert.Equal(new DockerVolumeMountResponse("db", "pg-db-1", "/var/lib/postgresql", false), Assert.Single(volume.Mounts));
        Assert.Null(volume.SizeBytes); // sizes are measured only when asked for
        Assert.False(volume.Deletable); // mounted
        Assert.Empty(list.Binds);
    }

    [Fact]
    public async Task List_WithSizes_ReportsEachVolumesSize()
    {
        var (ws, hostId, _) = await HostAsync();
        await AppliedPostgresAsync(ws, hostId);

        var list = await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "pg", sizes: true));

        Assert.Equal(FakeDockerApi.VolumeSize, Assert.Single(list.Volumes).SizeBytes);
    }

    [Fact]
    public async Task List_ComposeAppWithBindMount_ShowsTheHostPath()
    {
        var (ws, hostId, _) = await HostAsync();
        const string compose = "services:\n  web:\n    image: nginx:1.27\n    volumes:\n      - ./html:/usr/share/nginx/html\n";
        var app = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, "site", compose, null), TestJson.Options, Ct));
        Assert.Equal(RunStatus.Succeeded, (await RunAsync(ws, app.Id, DockerAppRunMode.Apply)).Run.Status);

        var list = await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "site"));

        Assert.Empty(list.Volumes);
        var bind = Assert.Single(list.Binds);
        Assert.Equal(("web", "site-web-1", "/usr/share/nginx/html", true), (bind.Service, bind.Container, bind.Destination, bind.ReadOnly));
        Assert.EndsWith("/.timeops/docker/site/html", bind.Source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_MountedVolume_IsInUse_NamingTheContainer()
    {
        var (ws, hostId, _) = await HostAsync();
        await AppliedPostgresAsync(ws, hostId);

        var error = await ApiAssert.Error(await DeleteAsync(ws, hostId, "pg_data"), HttpStatusCode.Conflict, DockerVolumeErrors.Codes.InUse);

        Assert.Contains("pg-db-1", error.Message, StringComparison.Ordinal);
        Assert.Single((await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "pg"))).Volumes);
    }

    [Fact]
    public async Task Uninstall_KeepsTheVolume_ThenDeleteRemovesIt_AndAuditsIt()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        Assert.Equal(RunStatus.Succeeded, (await RunAsync(ws, app.Id, DockerAppRunMode.Uninstall)).Run.Status);

        var kept = Assert.Single((await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "pg"))).Volumes);
        Assert.Equal(("pg_data", true), (kept.Name, kept.Deletable));
        Assert.Empty(kept.Mounts);

        var response = await DeleteAsync(ws, hostId, "pg_data");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(api.DockerApi.RemovedVolumes.ContainsKey((hostName, "pg_data")));
        Assert.Empty((await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "pg"))).Volumes);
        var audit = Assert.Single(await AuditAsync(ws.Id, $"{DockerAudit.VolumeTargetType}/{hostId}/pg_data"));
        Assert.Equal((AuditActions.DockerVolumeDelete, AuditCategory.Docker), (audit.Action, audit.Category));
        Assert.Contains("pg", audit.Details ?? "", StringComparison.Ordinal);
    }

    /// <summary>A project someone runs without TimeOps: shown as another project's, and deletable (the person's call).</summary>
    [Fact]
    public async Task Delete_VolumeOfAnotherProject_IsDeleted()
    {
        var (ws, hostId, hostName) = await HostAsync();
        api.Docker.Files.GetOrAdd(hostName, _ => new())["other"] = "services:\n  x:\n    image: x:1\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";

        var volume = Assert.Single((await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "other"))).Volumes);
        Assert.Equal((true, DockerManagedKind.Project, "other"), (volume.Deletable, volume.ManagedBy.Kind, volume.ManagedBy.Project));

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(ws, hostId, "other_data")).StatusCode);
        Assert.True(api.DockerApi.RemovedVolumes.ContainsKey((hostName, "other_data")));
    }

    /// <summary>TimeOps' own volume holds its database: never deletable, even when nothing mounts it.</summary>
    [Fact]
    public async Task Delete_VolumeOfTimeOpsItself_IsNotDeletable()
    {
        var (ws, hostId, hostName) = await HostAsync();
        api.Docker.Files.GetOrAdd(hostName, _ => new())["timeops"] = "services:\n  timeops:\n    image: x:1\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";

        var volume = Assert.Single((await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, "timeops"))).Volumes);
        Assert.Equal((false, DockerManagedKind.Instance), (volume.Deletable, volume.ManagedBy.Kind));

        await ApiAssert.Error(await DeleteAsync(ws, hostId, "timeops_data"), HttpStatusCode.Conflict, DockerVolumeErrors.Codes.NotDeletable);
        Assert.False(api.DockerApi.RemovedVolumes.ContainsKey((hostName, "timeops_data")));
    }

    [Fact]
    public async Task List_WithoutProject_ListsEveryVolumeOfTheHost_WithItsOwner()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var app = await AppliedPostgresAsync(ws, hostId);
        api.Docker.Files.GetOrAdd(hostName, _ => new())["other"] = "services:\n  x:\n    image: x:1\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";

        var list = await ApiAssert.Success<DockerVolumeListResponse>(await ws.Client.GetAsync(VolumesUrl(ws, hostId), Ct));

        Assert.Null(list.Project);
        var pg = Assert.Single(list.Volumes, v => v.Name == "pg_data");
        Assert.Equal(new DockerManagedBy(DockerManagedKind.App, app.Id, "pg", "pg"), pg.ManagedBy);
        Assert.Equal(DockerManagedKind.Project, Assert.Single(list.Volumes, v => v.Name == "other_data").ManagedBy.Kind);
    }

    /// <summary>The proxy's volume is the person's call too (the page warns): deletable once nothing mounts it.</summary>
    [Fact]
    public async Task Delete_VolumeOfTheProxy_NotMounted_IsDeleted()
    {
        var (ws, hostId, hostName) = await HostAsync();
        var installed = await ApiAssert.Success<DockerProxyInstallResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{DockerHostEndpoints.Group}/{hostId}{DockerProxyEndpoints.Proxy}"), new InstallDockerProxyRequest("ops@example.com", true, null),
            TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while ((await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{installed.RunId}"), Ct)))
               .Run.Status is RunStatus.Queued or RunStatus.Running)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
        // A named volume in the proxy's project (its template only binds directories), not mounted once it stops.
        var files = api.Docker.Files[hostName];
        files[DockerProxy.Project] += "\n# test\n      - certs:/certs\n";
        api.Docker.Running[hostName].TryRemove(DockerProxy.Project, out _);

        var listed = Assert.Single((await ApiAssert.Success<DockerVolumeListResponse>(await ListAsync(ws, hostId, DockerProxy.Project))).Volumes);
        Assert.Equal(($"{DockerProxy.Project}_certs", true, DockerManagedKind.Proxy), (listed.Name, listed.Deletable, listed.ManagedBy.Kind));
        Assert.Empty(listed.Mounts);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(ws, hostId, $"{DockerProxy.Project}_certs")).StatusCode);
        Assert.True(api.DockerApi.RemovedVolumes.ContainsKey((hostName, $"{DockerProxy.Project}_certs")));
    }

    [Fact]
    public async Task HostUnreachable_ListAndDelete_AreBadGateway()
    {
        var (ws, hostId, _) = await HostAsync(FakeDockerApi.OldApiPrefix);

        await ApiAssert.Error(await ListAsync(ws, hostId, "pg"), HttpStatusCode.BadGateway, DockerHostErrors.Codes.Unreachable);
        await ApiAssert.Error(await DeleteAsync(ws, hostId, "pg_data"), HttpStatusCode.BadGateway, DockerHostErrors.Codes.Unreachable);
    }

    [Fact]
    public async Task Delete_UnknownVolume_IsNotFound()
    {
        var (ws, hostId, _) = await HostAsync();

        await ApiAssert.Error(await DeleteAsync(ws, hostId, "nope_data"), HttpStatusCode.NotFound, DockerVolumeErrors.Codes.NotFound);
    }

    [Fact]
    public async Task BadNames_AreRefused()
    {
        var (ws, hostId, _) = await HostAsync();

        await ApiAssert.Error(await ListAsync(ws, hostId, "Not_A_Project"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await DeleteAsync(ws, hostId, "-bad"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task AnotherWorkspacesHost_IsNotFound()
    {
        var (_, hostId, _) = await HostAsync();
        var other = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ListAsync(other, hostId, "pg"), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await DeleteAsync(other, hostId, "pg_data"), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
    }
}
