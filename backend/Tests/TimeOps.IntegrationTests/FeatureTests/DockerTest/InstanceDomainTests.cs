using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using DockerApp = TimeOps.Domains.Entities.DockerApp;
using TimeOps.Infra.Contexts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>
/// Settings → Instance domain (spec 2026-12-07-instance-domain-design): the hidden system app <c>timeops</c> on the host
/// TimeOps runs on, its one domain through the ordinary domain flow, and the guards around it.
/// </summary>
public sealed class InstanceDomainTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string InstanceUrl(TestWorkspace ws) => ws.Url(InstanceDomainEndpoints.Group);
    private static string ProxyUrl(TestWorkspace ws, Guid hostId) => ws.Url($"{DockerHostEndpoints.Group}/{hostId}{DockerProxyEndpoints.Proxy}");
    private static string AppUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}");

    private sealed record Host(TestWorkspace Ws, DockerHostResponse Docker, string Address);

    private async Task<Host> HostAsync(TestWorkspace? workspace = null)
    {
        var ws = workspace ?? await TestWorkspace.CreateAsync(api);
        var address = ServerRequests.NewHost("docker");
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(address));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return new Host(ws, host, address);
    }

    /// <summary>A host with the proxy installed and TimeOps running on it (install.sh's compose project).</summary>
    private async Task<Host> ReadyHostAsync(TestWorkspace? workspace = null)
    {
        var host = await HostAsync(workspace);
        await InstallProxyAsync(host);
        api.Docker.StartInstance(host.Address);
        return host;
    }

    private static async Task<DockerAppRunDetailResponse> WaitRunAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{runId}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task InstallProxyAsync(Host host)
    {
        var installed = await ApiAssert.Success<DockerProxyInstallResponse>(await host.Ws.Client.PostAsJsonAsync(ProxyUrl(host.Ws, host.Docker.Id),
            new InstallDockerProxyRequest("ops@example.com", true, null), TestJson.Options, Ct));
        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(host.Ws, installed.RunId)).Run.Status);
    }

    private static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, Guid targetId, string hostname,
        InstanceDomainTargetKind kind = InstanceDomainTargetKind.DockerHost, HttpClient? client = null) =>
        (client ?? ws.Client).PutAsJsonAsync(InstanceUrl(ws), new SetInstanceDomainRequest(kind, targetId, hostname), TestJson.Options, Ct);

    private static async Task<InstanceDomainResponse> SetAsync(Host host, string hostname) =>
        await ApiAssert.Success<InstanceDomainResponse>(await PutAsync(host.Ws, host.Docker.Id, hostname));

    private static async Task<InstanceDomainResponse> GetAsync(TestWorkspace ws) =>
        await ApiAssert.Success<InstanceDomainResponse>(await ws.Client.GetAsync(InstanceUrl(ws), Ct));

    private async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met.");
            await Task.Delay(50, Ct); // polling the worker, not a timing assertion
        }
    }

    private string? ProxyFile(Host host, string file) =>
        api.Docker.ProxyFiles.GetValueOrDefault(host.Address)?.GetValueOrDefault(file);

    [Fact]
    public async Task Get_ListsOnlyHostsWithAProxy()
    {
        var ready = await ReadyHostAsync();
        await HostAsync(ready.Ws);

        var state = await GetAsync(ready.Ws);

        var target = Assert.Single(state.Targets);
        Assert.Equal(ready.Docker.Id, target.Id);
        Assert.Equal(InstanceDomainTargetKind.DockerHost, target.Kind);
        Assert.Null(state.Target);
        Assert.Null(state.AppId);
        Assert.Null(state.Domain);
    }

    [Fact]
    public async Task Set_CreatesHiddenSystemApp_AndRoutesToTimeOps()
    {
        var host = await ReadyHostAsync();

        var state = await SetAsync(host, "ops.example.com");

        Assert.Equal(host.Docker.Id, state.Target?.Id);
        Assert.NotNull(state.AppId);
        Assert.Equal("ops.example.com", state.Domain?.Hostname);
        Assert.Equal(InstanceDomain.Service, state.Domain?.Service);
        Assert.Equal(InstanceDomain.Port, state.Domain?.Port);
        Assert.True(state.Domain?.Https);

        // The route sync routes the domain to the timeops container like any application.
        var file = DockerProxy.AppFile(InstanceDomain.AppName);
        await WaitAsync(() => ProxyFile(host, file)?.Contains("ops.example.com", StringComparison.Ordinal) == true);
        Assert.Contains($":{InstanceDomain.Port}", ProxyFile(host, file));

        // Hidden from the Docker apps list, never written to the host.
        var apps = await ApiAssert.Success<PagedResponse<DockerAppSummaryResponse>>(await host.Ws.Client.GetAsync(host.Ws.Url(DockerAppEndpoints.Group), Ct));
        Assert.DoesNotContain(apps.Items, a => a.Id == state.AppId);
        Assert.DoesNotContain(api.Docker.Calls, c => c.Host == host.Address && c.Operation is "write" or "up" && c.Script.Contains(InstanceDomain.Compose, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Set_Again_ReplacesTheOneDomain()
    {
        var host = await ReadyHostAsync();
        var first = await SetAsync(host, "ops.example.com");

        var second = await ApiAssert.Success<InstanceDomainResponse>(await host.Ws.Client.PutAsJsonAsync(InstanceUrl(host.Ws),
            new SetInstanceDomainRequest(InstanceDomainTargetKind.DockerHost, host.Docker.Id, "admin.example.com", true, true), TestJson.Options, Ct));

        Assert.Equal(first.AppId, second.AppId);
        Assert.Equal(first.Domain?.Id, second.Domain?.Id);
        Assert.Equal("admin.example.com", second.Domain?.Hostname);
        Assert.True(second.Domain?.Hsts);
    }

    [Fact]
    public async Task Set_OnAnotherHost_MovesTheApp()
    {
        var first = await ReadyHostAsync();
        var second = await ReadyHostAsync(first.Ws);
        var before = await SetAsync(first, "ops.example.com");

        var after = await SetAsync(second, "ops.example.com");

        Assert.Equal(second.Docker.Id, after.Target?.Id);
        Assert.NotEqual(before.AppId, after.AppId);
        await ApiAssert.Error(await first.Ws.Client.GetAsync(AppUrl(first.Ws, before.AppId!.Value), Ct), HttpStatusCode.NotFound, DockerAppErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Delete_RemovesAppAndRoute()
    {
        var host = await ReadyHostAsync();
        var state = await SetAsync(host, "ops.example.com");
        var file = DockerProxy.AppFile(InstanceDomain.AppName);
        await WaitAsync(() => ProxyFile(host, file) is not null);

        Assert.Equal(HttpStatusCode.NoContent, (await host.Ws.Client.DeleteAsync(InstanceUrl(host.Ws), Ct)).StatusCode);

        var after = await GetAsync(host.Ws);
        Assert.Null(after.AppId);
        Assert.Null(after.Domain);
        await ApiAssert.Error(await host.Ws.Client.GetAsync(AppUrl(host.Ws, state.AppId!.Value), Ct), HttpStatusCode.NotFound, DockerAppErrors.Codes.NotFound);
        await WaitAsync(() => ProxyFile(host, file) is null);
        await ApiAssert.Error(await host.Ws.Client.DeleteAsync(InstanceUrl(host.Ws), Ct), HttpStatusCode.NotFound, InstanceDomainErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Set_ClusterTarget_IsNotSupportedYet()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await PutAsync(ws, Guid.NewGuid(), "ops.example.com", InstanceDomainTargetKind.Cluster),
            HttpStatusCode.BadRequest, InstanceDomainErrors.Codes.ClusterUnsupported);
    }

    [Fact]
    public async Task Set_UnknownHost_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await PutAsync(ws, Guid.NewGuid(), "ops.example.com"), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Set_HostWithoutProxy_IsRefused()
    {
        var host = await HostAsync();
        api.Docker.StartInstance(host.Address);

        await ApiAssert.Error(await PutAsync(host.Ws, host.Docker.Id, "ops.example.com"), HttpStatusCode.Conflict, InstanceDomainErrors.Codes.NoProxy);
    }

    [Fact]
    public async Task Set_HostWhereTimeOpsDoesNotRun_IsRefused_AndCreatesNothing()
    {
        var host = await HostAsync();
        await InstallProxyAsync(host);

        await ApiAssert.Error(await PutAsync(host.Ws, host.Docker.Id, "ops.example.com"), HttpStatusCode.Conflict, InstanceDomainErrors.Codes.NotHere);

        Assert.Null((await GetAsync(host.Ws)).AppId);
    }

    [Fact]
    public async Task Set_InvalidHostname_LeavesNoApp()
    {
        var host = await ReadyHostAsync();

        await ApiAssert.Error(await PutAsync(host.Ws, host.Docker.Id, "not a host"), HttpStatusCode.BadRequest, DomainErrors.Codes.Invalid);

        Assert.Null((await GetAsync(host.Ws)).AppId);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task NonAdmin_IsForbidden()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (account, user) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, account.Id, TimeOps.Domains.Entities.WorkspaceRoles.Admin); // of the workspace, not the system

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(InstanceUrl(ws), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(ws, Guid.NewGuid(), "ops.example.com", client: user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.DeleteAsync(InstanceUrl(ws), Ct)).StatusCode);
    }

    [Fact]
    public async Task InstanceApp_CannotBeUpdatedDeletedOrRun()
    {
        var host = await ReadyHostAsync();
        var appId = (await SetAsync(host, "ops.example.com")).AppId!.Value;

        await ApiAssert.Error(await host.Ws.Client.PutAsJsonAsync(AppUrl(host.Ws, appId), new UpdateDockerAppRequest(Compose, null), TestJson.Options, Ct),
            HttpStatusCode.Conflict, DockerAppErrors.Codes.System);
        await ApiAssert.Error(await host.Ws.Client.DeleteAsync(AppUrl(host.Ws, appId), Ct), HttpStatusCode.Conflict, DockerAppErrors.Codes.System);
        await ApiAssert.Error(await host.Ws.Client.PostAsJsonAsync($"{AppUrl(host.Ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Plan), TestJson.Options, Ct), HttpStatusCode.Conflict, DockerAppErrors.Codes.System);
    }

    [Fact]
    public async Task CreateApp_NamedTimeOps_IsReserved()
    {
        var host = await HostAsync();

        await ApiAssert.Error(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Docker.Id, InstanceDomain.AppName, Compose, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.NameReserved);
    }

    [Fact]
    public async Task Set_MoveRefused_KeepsTheOldDomain()
    {
        var first = await ReadyHostAsync();
        var second = await ReadyHostAsync(first.Ws);
        var before = await SetAsync(first, "ops.example.com");

        await ApiAssert.Error(await PutAsync(second.Ws, second.Docker.Id, "not a host"), HttpStatusCode.BadRequest, DomainErrors.Codes.Invalid);

        var after = await GetAsync(first.Ws);
        Assert.Equal(before.AppId, after.AppId);
        Assert.Equal(first.Docker.Id, after.Target?.Id);
        Assert.Equal("ops.example.com", after.Domain?.Hostname);
    }

    [Fact]
    public async Task InstanceApp_DomainRoutes_OnlyKeepTheFixedRoute()
    {
        var host = await ReadyHostAsync();
        var state = await SetAsync(host, "ops.example.com");
        var domains = AppUrl(host.Ws, state.AppId!.Value) + "/domains";

        // A second domain, another service or path, and Generate are refused; the instance app has one fixed route.
        await ApiAssert.Error(await host.Ws.Client.PostAsJsonAsync(domains,
                new SaveDockerDomainRequest("two.example.com", null, null, InstanceDomain.Service, null, true, null), TestJson.Options, Ct),
            HttpStatusCode.Conflict, DockerAppErrors.Codes.System);
        await ApiAssert.Error(await host.Ws.Client.PutAsJsonAsync($"{domains}/{state.Domain!.Id}",
                new SaveDockerDomainRequest("ops.example.com", "/admin", null, InstanceDomain.Service, null, true, null), TestJson.Options, Ct),
            HttpStatusCode.Conflict, DockerAppErrors.Codes.System);
        await ApiAssert.Error(await host.Ws.Client.PostAsync(domains + DockerAppDomainEndpoints.Generate, null, Ct), HttpStatusCode.Conflict, DockerAppErrors.Codes.System);
    }

    [Fact]
    public async Task Set_HostWithUserAppNamedTimeOps_IsRefused()
    {
        var host = await ReadyHostAsync();
        var legacy = await ApiAssert.Success<DockerAppResponse>(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Docker.Id, "legacy", Compose, null), TestJson.Options, Ct));
        // An application of that name from before the name was reserved.
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<DockerApp>().Where(a => a.Id == legacy.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Name, InstanceDomain.AppName), Ct);

        await ApiAssert.Error(await PutAsync(host.Ws, host.Docker.Id, "ops.example.com"), HttpStatusCode.Conflict, DockerAppErrors.Codes.NameTaken);

        Assert.Null((await GetAsync(host.Ws)).AppId);
    }

    [Fact]
    public async Task Set_HstsWithoutHttps_IsInvalid()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(InstanceUrl(ws),
                new SetInstanceDomainRequest(InstanceDomainTargetKind.DockerHost, Guid.NewGuid(), "ops.example.com", false, true), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PutAsync(ws, Guid.NewGuid(), ""), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }
}
