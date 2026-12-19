using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Outbox;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Docker;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>
/// Domains of Docker applications end to end (spec 2026-12-05-docker-domains-design): proxy install as a system app, domain
/// rules, the route sync worker writing Traefik files and joining networks, and the uninstall cleanup. Real workers,
/// scripted SSH / Docker daemon / Docker API, fake public DNS.
/// </summary>
public sealed class DockerDomainTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n  worker:\n    image: busybox\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string ProxyUrl(TestWorkspace ws, Guid hostId) => ws.Url($"{DockerHostEndpoints.Group}/{hostId}{DockerProxyEndpoints.Proxy}");
    private static string DomainsUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}/domains");
    private static string AppUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}");

    private sealed record Host(TestWorkspace Ws, DockerHostResponse Docker, string Address);

    private async Task<Host> HostAsync(string prefix = "docker")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var address = ServerRequests.NewHost(prefix);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(address));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return new Host(ws, host, address);
    }

    private static async Task<DockerAppResponse> AppAsync(Host host, string name = "shop", string compose = Compose) =>
        await ApiAssert.Success<DockerAppResponse>(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Docker.Id, name, compose, null), TestJson.Options, Ct));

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

    private static async Task RunAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode)
    {
        var started = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(mode), TestJson.Options, Ct));
        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(ws, started.Id)).Run.Status);
    }

    private static async Task<DockerProxyInstallResponse> InstallProxyAsync(Host host)
    {
        var installed = await ApiAssert.Success<DockerProxyInstallResponse>(await host.Ws.Client.PostAsJsonAsync(ProxyUrl(host.Ws, host.Docker.Id),
            new InstallDockerProxyRequest("ops@example.com", true, null), TestJson.Options, Ct));
        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(host.Ws, installed.RunId)).Run.Status);
        return installed;
    }

    private static Task<HttpResponseMessage> PostDomainAsync(TestWorkspace ws, Guid appId, string hostname, string service = "web", string? path = null,
        Guid? redirectTo = null, bool? https = null) =>
        ws.Client.PostAsJsonAsync(DomainsUrl(ws, appId), new SaveDockerDomainRequest(hostname, path, null, service, null, https, redirectTo), TestJson.Options, Ct);

    private static async Task<DockerDomainResponse> DomainAsync(TestWorkspace ws, Guid appId, string hostname, string service = "web", string? path = null,
        Guid? redirectTo = null) =>
        await ApiAssert.Success<DockerDomainResponse>(await PostDomainAsync(ws, appId, hostname, service, path, redirectTo));

    private static async Task<DockerDomainListResponse> ListAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<DockerDomainListResponse>(await ws.Client.GetAsync(DomainsUrl(ws, appId), Ct));

    /// <summary>Polls the Domains tab until every domain left pending (the worker ran).</summary>
    private static async Task<DockerDomainListResponse> SettledAsync(TestWorkspace ws, Guid appId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var list = await ListAsync(ws, appId);
            if (list.Domains.All(d => d.RouteStatus != DomainRouteStatus.Pending)) return list;
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Domains still pending.");
            await Task.Delay(50, Ct); // polling the worker, not a timing assertion
        }
    }

    /// <summary>Polls until the host has no open route sync message (the worker handled it and released the host's lease).</summary>
    private async Task RouteSyncDoneAsync(Host host)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            await using (var scope = api.Services.CreateAsyncScope())
            {
                var outbox = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
                if (!await outbox.HasOpenAsync(host.Ws.Id, OutboxMessageTypes.DockerRouteSync, host.Docker.Id, Ct)) return;
            }
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The host's route sync is still open.");
            await Task.Delay(50, Ct); // polling the worker, not a timing assertion
        }
    }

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
    public async Task InstallProxy_CreatesSystemApp_RunsIt_AndDetectsAddress()
    {
        var host = await HostAsync();

        var installed = await InstallProxyAsync(host);

        var proxy = await ApiAssert.Success<DockerProxyResponse>(await host.Ws.Client.GetAsync(ProxyUrl(host.Ws, host.Docker.Id), Ct));
        Assert.Equal(DockerProxyStatus.Running, proxy.State.Status);
        Assert.Equal(installed.AppId, proxy.State.AppId);
        Assert.Equal(DockerProxy.Project, proxy.State.AppName);
        Assert.Equal("ops@example.com", proxy.AcmeEmail);
        Assert.True(proxy.Staging);
        Assert.Equal(FakeDockerDaemon.PublicIpv4, proxy.PublicIpv4);
        var compose = api.Docker.Files[host.Address][DockerProxy.Project];
        Assert.Contains("traefik:v3.6", compose);
        Assert.Contains(DockerProxy.StagingCa, compose);
        Assert.DoesNotContain("docker.sock", compose);

        await ApiAssert.Error(await host.Ws.Client.PostAsJsonAsync(ProxyUrl(host.Ws, host.Docker.Id), new InstallDockerProxyRequest(null, null, null),
            TestJson.Options, Ct), HttpStatusCode.Conflict, DockerProxyErrors.Codes.Exists);
    }

    /// <summary>
    /// A proxy applied again on a wiped host (reinstalled server) writes <c>dynamic/timeops.yaml</c> before <c>compose up</c>,
    /// so the bind mount's source is the login user's like after Install, not a directory Docker creates as root.
    /// </summary>
    [Fact]
    public async Task ApplyProxy_OnAWipedHost_WritesTheSharedFile_BeforeUp()
    {
        var host = await HostAsync();
        var installed = await InstallProxyAsync(host);
        api.Docker.ProxyFiles[host.Address].Clear();
        var before = api.Ssh.Scripts.Count;

        await RunAsync(host.Ws, installed.AppId, DockerAppRunMode.Apply);

        Assert.NotNull(ProxyFile(host, DockerProxy.SharedFile));
        var scripts = api.Ssh.Scripts.Skip(before).Where(s => s.Host == host.Address).Select(s => s.Script).ToList();
        var written = scripts.FindIndex(s => s.Contains(".route.XXXXXX", StringComparison.Ordinal));
        var up = scripts.FindIndex(s => s.Contains(" up -d ", StringComparison.Ordinal) && !s.Contains("--dry-run", StringComparison.Ordinal));
        Assert.InRange(written, 0, up - 1);
    }

    private static string CaUrl(Host host) =>
        host.Ws.Url($"{DockerHostEndpoints.Group}/{host.Docker.Id}{DockerProxyEndpoints.CertificateAuthority}");

    [Fact]
    public async Task SetCa_Same_NoRun()
    {
        var host = await HostAsync("ca-same");
        await InstallProxyAsync(host); // staging

        var result = await ApiAssert.Success<DockerProxyCaResponse>(await host.Ws.Client.PutAsJsonAsync(CaUrl(host),
            new SetDockerProxyCaRequest(true), TestJson.Options, Ct));

        Assert.Null(result.RunId);
        Assert.True(result.Proxy.Staging);
        Assert.DoesNotContain(host.Address, api.Docker.AcmeBackups);
    }

    [Fact]
    public async Task SetCa_ToProduction_StartsApplyAndRerenders()
    {
        var host = await HostAsync("ca-prod");
        await InstallProxyAsync(host);

        var result = await ApiAssert.Success<DockerProxyCaResponse>(await host.Ws.Client.PutAsJsonAsync(CaUrl(host),
            new SetDockerProxyCaRequest(false), TestJson.Options, Ct));

        Assert.NotNull(result.RunId);
        Assert.False(result.Proxy.Staging);
        Assert.Equal("ops@example.com", result.Proxy.AcmeEmail); // other inputs kept
        Assert.Contains(host.Address, api.Docker.AcmeBackups);
        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(host.Ws, result.RunId.Value)).Run.Status);
        var compose = api.Docker.Files[host.Address][DockerProxy.Project];
        Assert.Contains(DockerProxy.ProductionCa, compose);
        Assert.DoesNotContain(DockerProxy.StagingCa, compose);
    }

    [Fact]
    public async Task SetCa_NoProxy_NotFound()
    {
        var host = await HostAsync("ca-none");

        await ApiAssert.Error(await host.Ws.Client.PutAsJsonAsync(CaUrl(host), new SetDockerProxyCaRequest(false), TestJson.Options, Ct),
            HttpStatusCode.NotFound, DockerProxyErrors.Codes.NotInstalled);
        await ApiAssert.Error(await host.Ws.Client.PutAsJsonAsync(CaUrl(host), new SetDockerProxyCaRequest(null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task InstallProxy_PortsTaken_ReturnsConflictNamingTheOwner()
    {
        var host = await HostAsync(FakeDockerDaemon.BusyPortsPrefix);

        var response = await host.Ws.Client.PostAsJsonAsync(ProxyUrl(host.Ws, host.Docker.Id), new InstallDockerProxyRequest(null, null, null),
            TestJson.Options, Ct);

        var error = await ApiAssert.Error(response, HttpStatusCode.Conflict, DockerProxyErrors.Codes.PortsTaken);
        Assert.Contains("nginx", error.Message);
        Assert.Null((await ApiAssert.Success<DockerProxyResponse>(await host.Ws.Client.GetAsync(ProxyUrl(host.Ws, host.Docker.Id), Ct))).State.AppId);
    }

    [Fact]
    public async Task ProxyTemplate_IsHiddenFromUsers()
    {
        var host = await HostAsync();

        var templates = await ApiAssert.Success<List<DockerTemplateResponse>>(await host.Ws.Client.GetAsync(host.Ws.Url(DockerTemplateEndpoints.Group), Ct));
        Assert.DoesNotContain(templates, t => t.Name == DockerProxy.Template);
        // Pages of existing applications ask for it (the proxy app's Configuration tab).
        var all = await ApiAssert.Success<List<DockerTemplateResponse>>(
            await host.Ws.Client.GetAsync(host.Ws.Url($"{DockerTemplateEndpoints.Group}?includeSystem=true"), Ct));
        Assert.Contains(all, t => t.Name == DockerProxy.Template);
        await ApiAssert.Error(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
                new CreateDockerAppRequest(host.Docker.Id, "edge", null, null, Template: DockerProxy.Template), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateUnknown);
    }

    [Fact]
    public async Task Addresses_SetAndValidate()
    {
        var host = await HostAsync();
        var url = host.Ws.Url($"{DockerHostEndpoints.Group}/{host.Docker.Id}{DockerProxyEndpoints.Addresses}");

        var set = await ApiAssert.Success<DockerProxyResponse>(await host.Ws.Client.PutAsJsonAsync(url,
            new SetDockerHostAddressesRequest("198.51.100.7", "2001:db8::7"), TestJson.Options, Ct));
        Assert.Equal(("198.51.100.7", "2001:db8::7"), (set.PublicIpv4, set.PublicIpv6));
        await ApiAssert.Error(await host.Ws.Client.PutAsJsonAsync(url, new SetDockerHostAddressesRequest("2001:db8::7", null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        var detected = await ApiAssert.Success<DockerProxyResponse>(await host.Ws.Client.PostAsync(
            host.Ws.Url($"{DockerHostEndpoints.Group}/{host.Docker.Id}{DockerProxyEndpoints.Detect}"), null, Ct));
        Assert.Equal(FakeDockerDaemon.PublicIpv4, detected.PublicIpv4);
        Assert.Null(detected.PublicIpv6);
    }

    [Fact]
    public async Task CreateDomain_AppNotDeployed_IsInactive_WithDnsResult()
    {
        var host = await HostAsync();
        var app = await AppAsync(host);

        var domain = await DomainAsync(host.Ws, app.Id, "Shop.Example.com");

        Assert.Equal("shop.example.com", domain.Hostname);
        Assert.Equal("/", domain.Path);
        Assert.Equal(80, domain.Port);
        Assert.True(domain.Https);
        Assert.Equal(DomainRouteStatus.Inactive, domain.RouteStatus);
        Assert.Equal(DomainDnsStatus.Missing, domain.DnsStatus);
        Assert.Equal(DomainCertStatus.NotChecked, domain.CertStatus);
        var list = await ListAsync(host.Ws, app.Id);
        Assert.Equal(["web", "worker"], list.Services);
        // Never deployed: no container port seen, so a domain without a port targets 80, the same port saved above.
        Assert.Equal(new Dictionary<string, int> { ["web"] = 80, ["worker"] = 80 }, list.DefaultPorts);
        Assert.Equal(DockerProxyStatus.NotInstalled, list.Proxy.Status);
    }

    [Fact]
    public async Task CreateDomain_InvalidRequests_ReturnErrors()
    {
        var host = await HostAsync();
        var app = await AppAsync(host);
        var other = await AppAsync(host, "blog");
        var first = await DomainAsync(host.Ws, app.Id, "shop.example.com");
        var redirect = await DomainAsync(host.Ws, app.Id, "www.shop.example.com", redirectTo: first.Id);

        var invalid = await ApiAssert.Error(await PostDomainAsync(host.Ws, app.Id, "https://x.com/a"), HttpStatusCode.BadRequest, DomainErrors.Codes.Invalid);
        Assert.NotNull(invalid.Details?["hostname"]);
        await ApiAssert.Error(await PostDomainAsync(host.Ws, app.Id, "a.example.com", service: "db"), HttpStatusCode.BadRequest,
            DomainErrors.Codes.ServiceUnknown);
        await ApiAssert.Error(await PostDomainAsync(host.Ws, other.Id, "SHOP.example.com"), HttpStatusCode.Conflict, DomainErrors.Codes.Taken);
        await DomainAsync(host.Ws, other.Id, "shop.example.com", path: "/blog"); // another path of the same hostname is free
        await ApiAssert.Error(await PostDomainAsync(host.Ws, app.Id, "old.example.com", redirectTo: redirect.Id), HttpStatusCode.BadRequest,
            DomainErrors.Codes.RedirectInvalid);
        await ApiAssert.Error(await PostDomainAsync(host.Ws, app.Id, "b.example.com", path: "/../x"), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await host.Ws.Client.DeleteAsync($"{DomainsUrl(host.Ws, app.Id)}/{first.Id}", Ct), HttpStatusCode.BadRequest,
            DomainErrors.Codes.RedirectInvalid);
        await ApiAssert.Error(await host.Ws.Client.DeleteAsync($"{DomainsUrl(host.Ws, app.Id)}/{Guid.NewGuid()}", Ct), HttpStatusCode.NotFound,
            DomainErrors.Codes.NotFound);
    }

    /// <summary>The template's web interface comes first, then its connection; a service neither names gets port 80.</summary>
    [Theory]
    [InlineData("rabbitmq", "rabbitmq", 15672)]
    [InlineData("postgres", "db", 5432)]
    [InlineData("wordpress", "wordpress", 80)]
    public async Task Domains_OfATemplate_OfferItsMainServiceAndPort(string template, string service, int port)
    {
        var host = await HostAsync();
        var app = await ApiAssert.Success<DockerAppResponse>(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Docker.Id, "shop", null, null, null, template, new Dictionary<string, string?>(), null), TestJson.Options, Ct));

        var list = await ListAsync(host.Ws, app.Id);

        Assert.Equal(service, list.Services[0]);
        Assert.Equal(port, list.DefaultPorts[service]);
        Assert.All(list.Services.Skip(1), s => Assert.Equal(80, list.DefaultPorts[s]));
        Assert.Equal(port, (await DomainAsync(host.Ws, app.Id, $"{template}.example.com", service)).Port);
    }

    [Fact]
    public async Task CreateDomain_LimitReached_ReturnsConflict()
    {
        var host = await HostAsync();
        var app = await AppAsync(host);
        for (var i = 0; i < 20; i++) await DomainAsync(host.Ws, app.Id, $"d{i}.example.com");

        await ApiAssert.Error(await PostDomainAsync(host.Ws, app.Id, "d20.example.com"), HttpStatusCode.Conflict, DomainErrors.Codes.Limit);
    }

    [Fact]
    public async Task CreateDomain_SameHostnameOnAnotherHost_Warns()
    {
        var host = await HostAsync();
        var app = await AppAsync(host);
        await DomainAsync(host.Ws, app.Id, "shared.example.com");
        var server = await ServerRequests.CreateAsync(host.Ws, ServerRequests.Create(ServerRequests.NewHost("second")));
        var second = await ApiAssert.Success<DockerHostResponse>(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerHostEndpoints.Group),
            new CreateDockerHostRequest(server.Id, "second"), TestJson.Options, Ct));
        var other = await AppAsync(host with { Docker = second }, "mirror");

        var domain = await DomainAsync(host.Ws, other.Id, "shared.example.com");

        Assert.Contains("shop", Assert.Single(domain.Warnings));
    }

    [Fact]
    public async Task Domain_DeployedAppWithoutProxy_WaitsForProxy_ThenRoutesAfterInstall()
    {
        var host = await HostAsync();
        var app = await AppAsync(host);
        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Apply);
        // A hostname of its own: the class shares one fake DNS, and an answer for "shop.example.com" would leak into the
        // tests that expect it to have no record (their order is not fixed).
        api.Dns.Answers["routed.example.com"] = new DnsAnswer([FakeDockerDaemon.PublicIpv4], [], true);
        await DomainAsync(host.Ws, app.Id, "routed.example.com");

        var waiting = await SettledAsync(host.Ws, app.Id);
        Assert.Equal(DomainRouteStatus.WaitingProxy, Assert.Single(waiting.Domains).RouteStatus);

        await InstallProxyAsync(host);
        var routed = await SettledAsync(host.Ws, app.Id);

        var domain = Assert.Single(routed.Domains);
        Assert.Equal(DomainRouteStatus.Active, domain.RouteStatus);
        Assert.Equal(DomainDnsStatus.Ok, domain.DnsStatus);
        Assert.Equal(DockerProxyStatus.Running, routed.Proxy.Status);
        var file = ProxyFile(host, "app-shop.yaml");
        Assert.NotNull(file);
        Assert.Contains("Host(`routed.example.com`)", file);
        Assert.Contains($"http://{app.ComposeProject}-web-1:80", file);
        Assert.Contains("certResolver: letsencrypt", file);
        Assert.Contains(DockerProxy.HttpsRedirectMiddleware, ProxyFile(host, DockerProxy.SharedFile));
        Assert.Contains($"{DockerProxy.Project}-traefik-1", api.DockerApi.Connections[(host.Address, $"{app.ComposeProject}_default")].Keys);
        // The app run never knew about domains: no change to its state.
        Assert.False((await ApiAssert.Success<DockerAppResponse>(await host.Ws.Client.GetAsync(AppUrl(host.Ws, app.Id), Ct))).NeedsApply);
    }

    [Fact]
    public async Task Domain_ServiceWithoutRunningContainer_Fails_WithoutRouter()
    {
        var host = await HostAsync();
        await InstallProxyAsync(host);
        var app = await AppAsync(host);
        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Apply);

        await DomainAsync(host.Ws, app.Id, "web.example.com");
        await DomainAsync(host.Ws, app.Id, "worker.example.com", service: "worker");
        var list = await SettledAsync(host.Ws, app.Id);

        var worker = list.Domains.Single(d => d.Service == "worker");
        Assert.Equal(DomainRouteStatus.Failed, worker.RouteStatus);
        Assert.Contains("'worker' has no running container", worker.RouteError);
        Assert.Equal(DomainRouteStatus.Active, list.Domains.Single(d => d.Service == "web").RouteStatus);
        Assert.DoesNotContain("worker.example.com", ProxyFile(host, "app-shop.yaml"));
    }

    [Fact]
    public async Task Domain_Hsts_WrittenToRoute_AndOffWithoutHttps()
    {
        var host = await HostAsync();
        await InstallProxyAsync(host);
        var app = await AppAsync(host);
        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Apply);

        var domain = await ApiAssert.Success<DockerDomainResponse>(await host.Ws.Client.PostAsJsonAsync(DomainsUrl(host.Ws, app.Id),
            new SaveDockerDomainRequest("shop.example.com", null, null, "web", null, true, null, Hsts: true), TestJson.Options, Ct));
        await SettledAsync(host.Ws, app.Id);

        Assert.True(domain.Hsts);
        Assert.Contains("stsSeconds: 31536000", ProxyFile(host, "app-shop.yaml"));

        await ApiAssert.Error(await host.Ws.Client.PutAsJsonAsync($"{DomainsUrl(host.Ws, app.Id)}/{domain.Id}",
                new SaveDockerDomainRequest("shop.example.com", null, null, "web", null, false, null, Hsts: true), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        var plain = await ApiAssert.Success<DockerDomainResponse>(await host.Ws.Client.PutAsJsonAsync($"{DomainsUrl(host.Ws, app.Id)}/{domain.Id}",
            new SaveDockerDomainRequest("shop.example.com", null, null, "web", null, false, null), TestJson.Options, Ct));
        await SettledAsync(host.Ws, app.Id);

        Assert.False(plain.Hsts);
        Assert.DoesNotContain("stsSeconds", ProxyFile(host, "app-shop.yaml"));
    }

    [Fact]
    public async Task DeleteLastDomain_RemovesRouteFile()
    {
        var host = await HostAsync();
        await InstallProxyAsync(host);
        var app = await AppAsync(host);
        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Apply);
        var domain = await DomainAsync(host.Ws, app.Id, "shop.example.com");
        await SettledAsync(host.Ws, app.Id);
        Assert.NotNull(ProxyFile(host, "app-shop.yaml"));

        Assert.Equal(HttpStatusCode.NoContent, (await host.Ws.Client.DeleteAsync($"{DomainsUrl(host.Ws, app.Id)}/{domain.Id}", Ct)).StatusCode);

        // No domain is left to be pending: the outbox message saved with the delete syncs the host and removes the file.
        await WaitAsync(() => ProxyFile(host, "app-shop.yaml") is null);
        Assert.NotNull(ProxyFile(host, DockerProxy.SharedFile));
    }

    [Fact]
    public async Task Uninstall_RemovesRoutes_DisconnectsProxy_DomainsInactive()
    {
        var host = await HostAsync();
        await InstallProxyAsync(host);
        var app = await AppAsync(host);
        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Apply);
        await DomainAsync(host.Ws, app.Id, "shop.example.com");
        await SettledAsync(host.Ws, app.Id);

        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Uninstall);

        Assert.Null(ProxyFile(host, "app-shop.yaml"));
        Assert.Empty(api.DockerApi.Connections[(host.Address, $"{app.ComposeProject}_default")]);
        // The run marks them pending; the route sync records them inactive (and removes a file a racing sync wrote).
        Assert.Equal(DomainRouteStatus.Inactive, Assert.Single((await SettledAsync(host.Ws, app.Id)).Domains).RouteStatus);
        Assert.Null(ProxyFile(host, "app-shop.yaml"));
    }

    [Fact]
    public async Task RouteSyncHandler_HostLeaseHeld_AsksRetry_ThenSyncs()
    {
        var host = await HostAsync();
        await InstallProxyAsync(host);
        // The proxy's apply published a route sync of the host: the real outbox worker may hold the host's lease right now.
        await RouteSyncDoneAsync(host);
        var work = new OutboxWork(host.Ws.Id, OutboxMessageTypes.DockerRouteSync, host.Docker.Id, "test-claim", 1);
        await using var scope = api.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IOutboxHandler>().OfType<DockerRouteSyncHandler>().Single();
        var hosts = scope.ServiceProvider.GetRequiredService<IDockerHostRepository>();
        Assert.True(await hosts.TryClaimRouteSyncAsync(host.Docker.Id, "another-sync", DateTime.UtcNow.AddMinutes(5), DateTime.UtcNow, Ct));

        var busy = await handler.HandleAsync(work, Ct);

        Assert.NotNull(busy.RetryAfter);
        Assert.Equal(DockerRouteSyncHandler.HostBusyReason, busy.Reason);

        await hosts.ReleaseRouteSyncAsync(host.Docker.Id, "another-sync", Ct);
        Assert.Same(OutboxOutcome.Done, await handler.HandleAsync(work, Ct));
        // The handler released its own lease.
        Assert.True(await hosts.TryClaimRouteSyncAsync(host.Docker.Id, "after", DateTime.UtcNow.AddMinutes(5), DateTime.UtcNow, Ct));
        await hosts.ReleaseRouteSyncAsync(host.Docker.Id, "after", Ct);
    }

    [Fact]
    public async Task RouteSyncHandler_HostDeleted_Done()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await using var scope = api.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IOutboxHandler>().OfType<DockerRouteSyncHandler>().Single();

        var outcome = await handler.HandleAsync(new OutboxWork(ws.Id, OutboxMessageTypes.DockerRouteSync, Guid.NewGuid(), "test-claim", 1), Ct);

        Assert.Same(OutboxOutcome.Done, outcome);
    }

    [Fact]
    public async Task Uninstall_WithoutProxy_StillSucceeds()
    {
        var host = await HostAsync();
        var app = await AppAsync(host);
        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Apply);
        await DomainAsync(host.Ws, app.Id, "shop.example.com");

        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Uninstall);

        Assert.Equal(DomainRouteStatus.Inactive, Assert.Single((await SettledAsync(host.Ws, app.Id)).Domains).RouteStatus);
    }

    [Fact]
    public async Task Generate_SslipHttpOnly_DnsSkipped()
    {
        var host = await HostAsync();
        var app = await AppAsync(host);
        await ApiAssert.Error(await host.Ws.Client.PostAsync($"{DomainsUrl(host.Ws, app.Id)}{DockerAppDomainEndpoints.Generate}", null, Ct),
            HttpStatusCode.BadRequest, DomainErrors.Codes.NoPublicAddress);
        await host.Ws.Client.PostAsync(host.Ws.Url($"{DockerHostEndpoints.Group}/{host.Docker.Id}{DockerProxyEndpoints.Detect}"), null, Ct);

        var domain = await ApiAssert.Success<DockerDomainResponse>(
            await host.Ws.Client.PostAsync($"{DomainsUrl(host.Ws, app.Id)}{DockerAppDomainEndpoints.Generate}", null, Ct));

        Assert.Matches("^shop-[a-z0-9]{6}\\.203-0-113-10\\.sslip\\.io$", domain.Hostname);
        Assert.True(domain.Generated);
        Assert.False(domain.Https);
        Assert.Equal(DomainDnsStatus.Skipped, domain.DnsStatus);
        Assert.Equal(DomainCertStatus.None, domain.CertStatus);
        Assert.Equal("web", domain.Service);
    }

    [Fact]
    public async Task DnsEntries_ListRecordsToCreate_AndRecheckUpdates()
    {
        var host = await HostAsync();
        await host.Ws.Client.PostAsync(host.Ws.Url($"{DockerHostEndpoints.Group}/{host.Docker.Id}{DockerProxyEndpoints.Detect}"), null, Ct);
        var app = await AppAsync(host);
        var domain = await DomainAsync(host.Ws, app.Id, "dns.example.com");

        var entries = await ApiAssert.Success<DnsEntriesResponse>(
            await host.Ws.Client.GetAsync($"{DomainsUrl(host.Ws, app.Id)}{DockerAppDomainEndpoints.DnsEntries}", Ct));
        var record = Assert.Single(entries.Records);
        Assert.Equal(("A", "dns.example.com", FakeDockerDaemon.PublicIpv4), (record.Type, record.Name, record.Value));
        Assert.Equal($"dns.example.com.\t300\tIN\tA\t{FakeDockerDaemon.PublicIpv4}\n", entries.Bind);

        api.Dns.Answers["dns.example.com"] = new DnsAnswer([FakeDockerDaemon.PublicIpv4], [], true);
        var rechecked = await ApiAssert.Success<DockerDomainResponse>(
            await host.Ws.Client.PostAsync($"{DomainsUrl(host.Ws, app.Id)}/{domain.Id}/check", null, Ct));
        Assert.Equal(DomainDnsStatus.Ok, rechecked.DnsStatus);
        Assert.Equal([FakeDockerDaemon.PublicIpv4], rechecked.DnsAddresses);
        Assert.Empty((await ApiAssert.Success<DnsEntriesResponse>(
            await host.Ws.Client.GetAsync($"{DomainsUrl(host.Ws, app.Id)}{DockerAppDomainEndpoints.DnsEntries}", Ct))).Records);
    }

    [Fact]
    public async Task ProxyApp_HasNoDomains_AndCannotBeDeletedWhileDomainsExist()
    {
        var host = await HostAsync();
        var installed = await InstallProxyAsync(host);
        var app = await AppAsync(host);
        await DomainAsync(host.Ws, app.Id, "shop.example.com");

        await ApiAssert.Error(await PostDomainAsync(host.Ws, installed.AppId, "proxy.example.com", service: DockerProxy.Service), HttpStatusCode.BadRequest,
            DomainErrors.Codes.ProxyApp);
        await ApiAssert.Error(await host.Ws.Client.DeleteAsync($"{AppUrl(host.Ws, installed.AppId)}?forget=true", Ct), HttpStatusCode.Conflict,
            DockerProxyErrors.Codes.InUse);
    }

    [Fact]
    public async Task UpdateDomain_ChangesRoute_AndAuditsEachChange()
    {
        var host = await HostAsync();
        await InstallProxyAsync(host);
        var app = await AppAsync(host);
        await RunAsync(host.Ws, app.Id, DockerAppRunMode.Apply);
        var domain = await DomainAsync(host.Ws, app.Id, "shop.example.com");
        await SettledAsync(host.Ws, app.Id);

        var updated = await ApiAssert.Success<DockerDomainResponse>(await host.Ws.Client.PutAsJsonAsync($"{DomainsUrl(host.Ws, app.Id)}/{domain.Id}",
            new SaveDockerDomainRequest("shop.example.com", "/api", true, "web", 8080, false, null), TestJson.Options, Ct));
        Assert.Equal(("/api", true, 8080, false), (updated.Path, updated.StripPath, updated.Port, updated.Https));
        Assert.Equal(DomainCertStatus.None, updated.CertStatus);
        await SettledAsync(host.Ws, app.Id);

        var file = ProxyFile(host, "app-shop.yaml")!;
        Assert.Contains("PathPrefix(`/api`)", file);
        Assert.Contains($"http://{app.ComposeProject}-web-1:8080", file);
        Assert.DoesNotContain("certResolver", file);
    }
}
