using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.DomainNames;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>The workspace's Domains page (<c>GET /domains</c>): every domain with its certificate, filters and search.</summary>
public sealed partial class DockerCertificateTests
{
    private static string WorkspaceDomainsUrl(TestWorkspace ws, string query = "") => ws.Url(DomainEndpoints.Group) + query;

    private static async Task<PagedResponse<DomainListItemResponse>> ListWorkspaceAsync(TestWorkspace ws, string query = "") =>
        await ApiAssert.Success<PagedResponse<DomainListItemResponse>>(await ws.Client.GetAsync(WorkspaceDomainsUrl(ws, query), Ct));

    /// <summary>Adds a domain to the routed application and waits until the route sync made every domain active.</summary>
    private async Task AddRoutedDomainAsync(Routed routed, string hostname)
    {
        api.Dns.Answers[hostname] = new DnsAnswer([FakeDockerDaemon.PublicIpv4], [], true);
        await ApiAssert.Success<DockerDomainResponse>(await routed.Ws.Client.PostAsJsonAsync(DomainsUrl(routed.Ws, routed.AppId),
            new SaveDockerDomainRequest(hostname, null, null, "web", null, true, null), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while ((await ListAsync(routed.Ws, routed.AppId)).Domains.Any(d => d.RouteStatus != DomainRouteStatus.Active))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"{hostname} not routed.");
            await Task.Delay(50, Ct); // polling the route sync worker, not a timing assertion
        }
    }

    /// <summary>One application with an issued certificate ending in 5 days and one still pending.</summary>
    private async Task<Routed> TwoDomainsAsync(string prefix)
    {
        var soon = $"soon.{prefix}.example.com";
        var pending = $"pending.{prefix}.example.com";
        api.Certificates.Served[soon] = Issued(DateTime.UtcNow.AddDays(5));
        api.Certificates.Served[pending] = Pending();
        var routed = await RoutedAsync(soon);
        await AddRoutedDomainAsync(routed, pending);
        return routed;
    }

    [Fact]
    public async Task List_OwnWorkspaceOnly()
    {
        const string mine = "mine.list.example.com";
        api.Certificates.Served[mine] = Issued(DateTime.UtcNow.AddDays(60));
        var routed = await RoutedAsync(mine);
        await RoutedAsync("theirs.list.example.com");

        var page = await ListWorkspaceAsync(routed.Ws);

        var item = Assert.Single(page.Items);
        Assert.Equal(1, page.Total);
        Assert.Equal(mine, item.Hostname);
        Assert.Equal(DomainRuntimes.Docker, item.Runtime);
        Assert.Equal(routed.AppId, item.AppId);
        Assert.Equal("shop", item.AppName);
        Assert.Equal(routed.HostId, item.TargetId);
        Assert.False(string.IsNullOrEmpty(item.TargetName));
        Assert.Equal(DomainCertStatus.Issued, item.CertStatus);
        Assert.Equal(LeIssuer, item.CertIssuer);
        Assert.Null(item.CertHint);
    }

    [Fact]
    public async Task List_FilterExpiring()
    {
        var routed = await TwoDomainsAsync("expiring");
        api.Certificates.Served["later.expiring.example.com"] = Issued(DateTime.UtcNow.AddDays(60));
        await AddRoutedDomainAsync(routed, "later.expiring.example.com");

        var page = await ListWorkspaceAsync(routed.Ws, "?expiringWithinDays=14");

        Assert.Equal(["soon.expiring.example.com"], page.Items.Select(i => i.Hostname));
    }

    [Fact]
    public async Task List_FilterCertStatus()
    {
        var routed = await TwoDomainsAsync("status");

        var pending = await ListWorkspaceAsync(routed.Ws, "?certStatus=pending");
        var all = await ListWorkspaceAsync(routed.Ws, "?sortBy=hostname&sortDesc=true");

        var item = Assert.Single(pending.Items);
        Assert.Equal("pending.status.example.com", item.Hostname);
        Assert.Equal(DomainCertStatus.Pending, item.CertStatus);
        Assert.NotNull(item.CertHint);
        Assert.Equal(["soon.status.example.com", "pending.status.example.com"], all.Items.Select(i => i.Hostname));
    }

    [Fact]
    public async Task List_Search_Hostname()
    {
        var routed = await TwoDomainsAsync("search");

        var page = await ListWorkspaceAsync(routed.Ws, "?search=SOON.search&pageSize=1");

        Assert.Equal(["soon.search.example.com"], page.Items.Select(i => i.Hostname));
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_UnknownCertStatus_ReturnsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ws.Client.GetAsync(WorkspaceDomainsUrl(ws, "?certStatus=bogus"), Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.GetAsync(WorkspaceDomainsUrl(ws, "?expiringWithinDays=-1"), Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task List_NotChecked_SnakeCaseFilter_IsAccepted()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var page = await ListWorkspaceAsync(ws, "?certStatus=not_checked");

        Assert.Empty(page.Items);
    }
}
