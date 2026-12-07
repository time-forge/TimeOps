using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Workers;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Settings;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.DomainNames;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;
using TimeOps.Infra.Services.Docker;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using EntityCert = TimeOps.Domains.Entities.DomainCertStatus;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>
/// Certificate status of Docker domains (spec 2026-12-06-certificates-design "C1"): what the probe sees is recorded, a
/// pending certificate fails after the issue timeout with the proxy's error, an unreachable proxy never hides the last
/// status, and a user change made during a probe wins. The probe is <c>FakeCertificateProbe</c>; time is controlled.
/// </summary>
public sealed partial class DockerCertificateTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private const string LeIssuer = "CN=R11, O=Let's Encrypt, C=US";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Routed(TestWorkspace Ws, Guid HostId, Guid AppId, DockerDomainResponse Domain);

    private static string DomainsUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}/domains");

    /// <summary>A Docker host with a running proxy and a deployed app whose HTTPS domain is routed (route active).</summary>
    private async Task<Routed> RoutedAsync(string hostname, bool https = true)
    {
        api.Dns.Answers[hostname] = new DnsAnswer([FakeDockerDaemon.PublicIpv4], [], true); // DNS points at the host
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("cert")));
        var host = await ApiAssert.Success<DockerHostResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group),
            new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        var proxy = await ApiAssert.Success<DockerProxyInstallResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{DockerHostEndpoints.Group}/{host.Id}{DockerProxyEndpoints.Proxy}"), new InstallDockerProxyRequest(null, null, null),
            TestJson.Options, Ct));
        await WaitRunAsync(ws, proxy.RunId);
        var app = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Id, "shop", Compose, null), TestJson.Options, Ct));
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{DockerAppEndpoints.Group}/{app.Id}{DockerAppRunEndpoints.AppRuns}"), new StartDockerAppRunRequest(DockerAppRunMode.Apply),
            TestJson.Options, Ct));
        await WaitRunAsync(ws, run.Id);
        await ApiAssert.Success<DockerDomainResponse>(await ws.Client.PostAsJsonAsync(DomainsUrl(ws, app.Id),
            new SaveDockerDomainRequest(hostname, null, null, "web", null, https, null), TestJson.Options, Ct));
        var domain = await ActiveAsync(ws, app.Id);
        return new Routed(ws, host.Id, app.Id, domain);
    }

    private static async Task WaitRunAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{runId}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running))
            {
                Assert.Equal(RunStatus.Succeeded, detail.Run.Status);
                return;
            }
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task<DockerDomainResponse> ActiveAsync(TestWorkspace ws, Guid appId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var domain = (await ListAsync(ws, appId)).Domains.Single();
            if (domain.RouteStatus == DomainRouteStatus.Active) return domain;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Domain still {domain.RouteStatus}.");
            await Task.Delay(50, Ct); // polling the route sync worker, not a timing assertion
        }
    }

    private static async Task<DockerDomainListResponse> ListAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<DockerDomainListResponse>(await ws.Client.GetAsync(DomainsUrl(ws, appId), Ct));

    private static async Task<DockerDomainResponse> DomainAsync(Routed routed) => (await ListAsync(routed.Ws, routed.AppId)).Domains.Single();

    /// <summary>Runs the check as the worker does, at <paramref name="clock"/>'s time.</summary>
    private async Task CheckAsync(Routed routed, ManualClock clock)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var check = new DockerCertificateCheck(sp.GetRequiredService<IDockerAppRepository>(), sp.GetRequiredService<IDockerHostRepository>(),
            sp.GetRequiredService<IDockerProxyLocator>(), sp.GetRequiredService<DockerHostSessions>(), sp.GetRequiredService<ICertificateProbe>(),
            sp.GetRequiredService<ISettingsService>(), clock, NullLogger<DockerCertificateCheck>.Instance);
        await check.CheckHostAsync(routed.Ws.Id, routed.HostId, Ct);
    }

    private static CertificateObservation Issued(DateTime notAfter) => new(EntityCert.Issued, LeIssuer, notAfter, null);

    private static CertificateObservation Pending() => new(EntityCert.Pending, null, null, null);

    /// <summary>A 90-day certificate issued <paramref name="ageDays"/> ago (relative to the real clock: the Api's responses use it).</summary>
    private static CertificateObservation IssuedAged(int ageDays, out DateTime notAfter)
    {
        var notBefore = DateTime.UtcNow.Date.AddDays(-ageDays);
        notAfter = notBefore.AddDays(90);
        return new CertificateObservation(EntityCert.Issued, LeIssuer, notAfter, null, notBefore);
    }

    private static async Task<IReadOnlyList<Guid>> RenewalOverdueIdsAsync(TestWorkspace ws) =>
        (await ApiAssert.Success<PagedResponse<DomainListItemResponse>>(
            await ws.Client.GetAsync(ws.Url(DomainEndpoints.Group) + "?renewalOverdue=true", Ct))).Items.Select(i => i.Id).ToList();

    [Fact]
    public async Task Check_RenewalOverdue_RecordsTheProxyError_AndIsListed()
    {
        const string name = "overdue.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = IssuedAged(70, out var notAfter); // 20 days left: the proxy should have renewed 10 days ago
        const string proxyError = "level=error msg=\"Error renewing certificate from LE: {overdue.cert.example.com []}\" error=\"urn:ietf:params:acme:error:caa: CAA record prevents issuance\"";
        api.Docker.AcmeErrors[name] = proxyError;

        await CheckAsync(routed, new ManualClock(DateTime.UtcNow));

        var domain = await DomainAsync(routed);
        Assert.Equal(DomainCertStatus.Issued, domain.CertStatus);
        Assert.True(domain.CertRenewalOverdue);
        Assert.Equal(notAfter - CertificateRenewal.ProxyRenewLead + TimeSpan.FromDays(DomainsOptions.DefaultCertificateRenewalGraceDays), domain.CertRenewBy);
        Assert.Equal(proxyError, domain.CertError);
        Assert.Equal(CertificateHints.Caa, domain.CertHint);
        Assert.Contains(domain.Id, await RenewalOverdueIdsAsync(routed.Ws));
    }

    [Fact]
    public async Task Check_RenewalOverdue_NoProxyLine_SaysSo()
    {
        const string name = "overdue-silent.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = IssuedAged(70, out _);

        await CheckAsync(routed, new ManualClock(DateTime.UtcNow));

        var domain = await DomainAsync(routed);
        Assert.True(domain.CertRenewalOverdue);
        Assert.Equal(DockerCertificateCheck.RenewalNoReason, domain.CertError);
        Assert.Equal(CertificateHints.RenewalOverdue, domain.CertHint);
    }

    [Fact]
    public async Task RouteSync_SeesIssuedCertificate_RecordsRenewBy()
    {
        const string name = "synced.cert.example.com";
        api.Certificates.Served[name] = IssuedAged(10, out var notAfter); // served before the domain exists: the sync's probe sees it

        var routed = await RoutedAsync(name);

        Assert.Equal(DomainCertStatus.Issued, routed.Domain.CertStatus);
        Assert.Equal(notAfter - CertificateRenewal.ProxyRenewLead + TimeSpan.FromDays(DomainsOptions.DefaultCertificateRenewalGraceDays),
            routed.Domain.CertRenewBy);
    }

    [Fact]
    public async Task Check_FreshCertificate_NotOverdue_NotListed()
    {
        const string name = "fresh.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = IssuedAged(10, out var notAfter);

        await CheckAsync(routed, new ManualClock(DateTime.UtcNow));

        var domain = await DomainAsync(routed);
        Assert.False(domain.CertRenewalOverdue);
        Assert.Equal(notAfter - CertificateRenewal.ProxyRenewLead + TimeSpan.FromDays(DomainsOptions.DefaultCertificateRenewalGraceDays), domain.CertRenewBy);
        Assert.Null(domain.CertError);
        Assert.Null(domain.CertHint);
        Assert.DoesNotContain(domain.Id, await RenewalOverdueIdsAsync(routed.Ws));
    }

    [Fact]
    public async Task Check_Issued_RecordsIssuerAndExpiry()
    {
        const string name = "issued.cert.example.com";
        var routed = await RoutedAsync(name);
        var notAfter = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        api.Certificates.Served[name] = Issued(notAfter);

        await CheckAsync(routed, new ManualClock(DateTime.UtcNow));

        var domain = await DomainAsync(routed);
        Assert.Equal(DomainCertStatus.Issued, domain.CertStatus);
        Assert.Equal(LeIssuer, domain.CertIssuer);
        Assert.Equal(notAfter, domain.CertNotAfter);
        Assert.NotNull(domain.CertCheckedAt);
        Assert.Null(domain.CertError);
        Assert.Null(domain.CertHint);
    }

    [Fact]
    public async Task Check_PendingWithinTimeout_StaysPending_ThenFailsWithTheProxyError()
    {
        const string name = "late.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = Pending();
        const string proxyError = "level=error msg=\"Unable to obtain ACME certificate for domains [late.cert.example.com]\" error=\"urn:ietf:params:acme:error:unauthorized: 404\"";
        api.Docker.AcmeErrors[name] = proxyError;
        var clock = new ManualClock(DateTime.UtcNow);

        await CheckAsync(routed, clock);
        clock.Advance(TimeSpan.FromMinutes(DomainsOptions.DefaultCertificateIssueTimeoutMinutes - 1));
        await CheckAsync(routed, clock);

        var pending = await DomainAsync(routed);
        Assert.Equal(DomainCertStatus.Pending, pending.CertStatus);
        Assert.Equal(CertificateHints.Pending, pending.CertHint);

        clock.Advance(TimeSpan.FromMinutes(2));
        await CheckAsync(routed, clock);

        var failed = await DomainAsync(routed);
        Assert.Equal(DomainCertStatus.Failed, failed.CertStatus);
        Assert.Equal(proxyError, failed.CertError);
        Assert.Equal(CertificateHints.Challenge, failed.CertHint);
    }

    [Fact]
    public async Task Check_PendingPastTimeout_NoProxyLine_FailsWithTimeoutReason()
    {
        const string name = "silent.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = Pending();
        var clock = new ManualClock(DateTime.UtcNow);

        await CheckAsync(routed, clock);
        clock.Advance(TimeSpan.FromMinutes(DomainsOptions.DefaultCertificateIssueTimeoutMinutes + 1));
        await CheckAsync(routed, clock);

        var domain = await DomainAsync(routed);
        Assert.Equal(DomainCertStatus.Failed, domain.CertStatus);
        Assert.Equal(DockerCertificateCheck.IssueTimedOut, domain.CertError);
    }

    [Fact]
    public async Task Check_HostUnreachable_KeepsTheLastStatus()
    {
        const string name = "keep.cert.example.com";
        var routed = await RoutedAsync(name);
        var notAfter = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        api.Certificates.Served[name] = Issued(notAfter);
        await CheckAsync(routed, new ManualClock(DateTime.UtcNow));

        api.Certificates.Served[name] = new CertificateObservation(EntityCert.NotChecked, null, null, "ssh: connection refused");
        await CheckAsync(routed, new ManualClock(DateTime.UtcNow));

        var domain = await DomainAsync(routed);
        Assert.Equal(DomainCertStatus.Issued, domain.CertStatus);
        Assert.Equal(notAfter, domain.CertNotAfter);
        Assert.Equal("ssh: connection refused", domain.CertError);
    }

    [Fact]
    public async Task Check_HttpsOff_NotProbed()
    {
        const string name = "plain.cert.example.com";
        var routed = await RoutedAsync(name, https: false);

        await CheckAsync(routed, new ManualClock(DateTime.UtcNow));

        Assert.DoesNotContain(name, api.Certificates.Probed);
        Assert.Equal(DomainCertStatus.None, (await DomainAsync(routed)).CertStatus);
    }

    [Fact]
    public async Task Check_UserEditDuringProbe_UserWins()
    {
        const string name = "edit.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = Issued(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var edited = 0;
        api.Certificates.BeforeAnswer = async () =>
        {
            if (Interlocked.Exchange(ref edited, 1) == 1) return;
            await ApiAssert.Success<DockerDomainResponse>(await routed.Ws.Client.PutAsJsonAsync($"{DomainsUrl(routed.Ws, routed.AppId)}/{routed.Domain.Id}",
                new SaveDockerDomainRequest(name, null, null, "web", 8080, true, null), TestJson.Options, Ct));
        };
        try
        {
            await CheckAsync(routed, new ManualClock(DateTime.UtcNow));
        }
        finally
        {
            api.Certificates.BeforeAnswer = null;
        }

        var domain = await DomainAsync(routed);
        Assert.Equal(8080, domain.Port); // the user's change is kept
    }

    [Fact]
    public async Task Recheck_Domain_ProbesNow()
    {
        const string name = "recheck.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = Issued(new DateTime(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc));

        var domain = await ApiAssert.Success<DockerDomainResponse>(await routed.Ws.Client.PostAsync(
            $"{DomainsUrl(routed.Ws, routed.AppId)}/{routed.Domain.Id}/check", null, Ct));

        Assert.Equal(DomainCertStatus.Issued, domain.CertStatus);
        Assert.Equal(LeIssuer, domain.CertIssuer);
    }

    [Fact]
    public async Task Worker_DueHosts_AreChecked()
    {
        const string name = "worker.cert.example.com";
        var routed = await RoutedAsync(name);
        api.Certificates.Served[name] = Issued(new DateTime(2027, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        // The route sync's probe saw "not checked" (an attempt): due again after the retry interval.
        var later = new ManualClock(DateTime.UtcNow + TimeSpan.FromMinutes(DomainsOptions.DefaultCertificateRetryMinutes + 1));
        var worker = new DockerCertificateWorker(api.Services.GetRequiredService<IServiceScopeFactory>(), later,
            NullLogger<DockerCertificateWorker>.Instance);

        await worker.RunRoundAsync(Ct);

        Assert.Equal(DomainCertStatus.Issued, (await DomainAsync(routed)).CertStatus);
    }

    /// <summary>A clock the test moves (no package needed).</summary>
    private sealed class ManualClock(DateTime start) : TimeProvider
    {
        private DateTime _now = start;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => new(_now, TimeSpan.Zero);
    }
}
