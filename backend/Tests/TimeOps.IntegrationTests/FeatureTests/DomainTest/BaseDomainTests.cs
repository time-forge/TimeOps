using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.DomainNames;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DomainTest;

/// <summary>
/// Base domains (spec 2026-12-07-base-domains-design): CRUD, the default per Docker host, the wildcard DNS check, and
/// "Generate domain" using the default. Fake public DNS with wildcard answers.
/// </summary>
public sealed class BaseDomainTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Host(TestWorkspace Ws, DockerHostResponse Docker);

    private static string Url(TestWorkspace ws, string? suffix = null) => ws.Url(BaseDomainEndpoints.Group + suffix);

    private async Task<Host> HostAsync(TestWorkspace? ws = null, bool detect = true)
    {
        ws ??= await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        if (detect) // public addresses: the wildcard must point at them
            await ws.Client.PostAsync(ws.Url($"{DockerHostEndpoints.Group}/{host.Id}{DockerProxyEndpoints.Detect}"), null, Ct);
        return new Host(ws, host);
    }

    private static Task<HttpResponseMessage> PostAsync(Host host, string name, bool? isDefault = null) =>
        host.Ws.Client.PostAsJsonAsync(Url(host.Ws), new CreateBaseDomainRequest(name, host.Docker.Id, isDefault), TestJson.Options, Ct);

    private static async Task<BaseDomainResponse> CreateAsync(Host host, string name, bool? isDefault = null) =>
        await ApiAssert.Success<BaseDomainResponse>(await PostAsync(host, name, isDefault));

    private static async Task<IReadOnlyList<BaseDomainResponse>> ListAsync(TestWorkspace ws, Guid? hostId = null) =>
        (await ApiAssert.Success<BaseDomainListResponse>(
            await ws.Client.GetAsync(Url(ws) + (hostId is { } id ? $"?dockerHostId={id}" : ""), Ct))).Items;

    private static string Unique(string label) => $"{label}-{Guid.NewGuid():N}"[..20] + ".example.com";

    [Fact]
    public async Task Create_FirstOfHost_IsDefault_WildcardMissing_SuggestsRecord()
    {
        var host = await HostAsync();
        var name = Unique("apps");

        var created = await CreateAsync(host, name, isDefault: false);

        Assert.Equal(name, created.Name);
        Assert.True(created.IsDefault); // the first one of a host always is
        Assert.Equal((BaseDomainTargets.DockerHost, host.Docker.Id, host.Docker.Name), (created.TargetType, created.TargetId, created.TargetName));
        Assert.Equal(DomainDnsStatus.Missing, created.DnsStatus);
        var record = Assert.Single(created.Records);
        Assert.Equal(("A", "*." + name, FakeDockerDaemon.PublicIpv4), (record.Type, record.Name, record.Value));
        // The check asked for a random label under the base domain, never the base name itself.
        Assert.Contains(api.Dns.Queries, q => q.StartsWith("timeops-check-", StringComparison.Ordinal) && q.EndsWith("." + name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Create_WildcardPointsAtHost_DnsOk_NoRecords_StarPrefixAccepted()
    {
        var host = await HostAsync();
        var name = Unique("ok");
        api.Dns.Answers["*." + name] = new DnsAnswer([FakeDockerDaemon.PublicIpv4], [], true);

        var created = await CreateAsync(host, "*." + name.ToUpperInvariant());

        Assert.Equal(name, created.Name);
        Assert.Equal(DomainDnsStatus.Ok, created.DnsStatus);
        Assert.Equal([FakeDockerDaemon.PublicIpv4], created.DnsAddresses);
        Assert.Empty(created.Records);
        Assert.NotNull(created.DnsCheckedAt);
    }

    [Fact]
    public async Task Check_AfterWildcardCreated_Ok()
    {
        var host = await HostAsync();
        var name = Unique("later");
        var created = await CreateAsync(host, name);
        Assert.Equal(DomainDnsStatus.Missing, created.DnsStatus);
        api.Dns.Answers["*." + name] = new DnsAnswer([FakeDockerDaemon.PublicIpv4], [], true);

        var checkedNow = await ApiAssert.Success<BaseDomainResponse>(
            await host.Ws.Client.PostAsync(Url(host.Ws, $"/{created.Id}/check"), null, Ct));

        Assert.Equal(DomainDnsStatus.Ok, checkedNow.DnsStatus);
        Assert.Equal(DomainDnsStatus.Ok, Assert.Single(await ListAsync(host.Ws)).DnsStatus);
    }

    [Theory]
    [InlineData("203.0.113.10")]
    [InlineData("https://apps.example.com")]
    [InlineData("localhost")]
    [InlineData("shop-abc123.203-0-113-10.sslip.io")]
    public async Task Create_InvalidName_ReturnsBadRequest(string name)
    {
        var host = await HostAsync(detect: false);

        await ApiAssert.Error(await PostAsync(host, name), HttpStatusCode.BadRequest, BaseDomainErrors.Codes.Invalid);
    }

    [Fact]
    public async Task Create_TooLong_ReturnsBadRequest()
    {
        var host = await HostAsync(detect: false);
        var name = string.Join('.', Enumerable.Repeat(new string('a', 60), 3)) + ".example.com"; // valid hostname, no room for a label

        await ApiAssert.Error(await PostAsync(host, name), HttpStatusCode.BadRequest, BaseDomainErrors.Codes.Invalid);
    }

    [Fact]
    public async Task Create_SameNameTwiceOnHost_ReturnsConflict_OtherHostAllowed()
    {
        var host = await HostAsync(detect: false);
        var name = Unique("dup");
        await CreateAsync(host, name);

        await ApiAssert.Error(await PostAsync(host, name), HttpStatusCode.Conflict, BaseDomainErrors.Codes.Taken);

        var other = await HostAsync(host.Ws, detect: false);
        await CreateAsync(other, name);
        Assert.Single(await ListAsync(host.Ws, other.Docker.Id));
        Assert.Equal(2, (await ListAsync(host.Ws)).Count);
    }

    [Fact]
    public async Task Create_UnknownHost_ReturnsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Url(ws), new CreateBaseDomainRequest(Unique("x"), Guid.NewGuid()), TestJson.Options, Ct),
            HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Create_EmptyName_ReturnsValidationError()
    {
        var host = await HostAsync(detect: false);

        await ApiAssert.Error(await PostAsync(host, ""), HttpStatusCode.BadRequest, TimeOps.Application.Common.CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task CreateOrUpdate_Default_MovesTheDefault()
    {
        var host = await HostAsync(detect: false);
        var first = await CreateAsync(host, Unique("one"));
        var second = await CreateAsync(host, Unique("two"), isDefault: true);

        var list = await ListAsync(host.Ws, host.Docker.Id);
        Assert.Equal([second.Id, first.Id], list.Select(b => b.Id)); // default first
        Assert.False(list.Single(b => b.Id == first.Id).IsDefault);

        var updated = await ApiAssert.Success<BaseDomainResponse>(await host.Ws.Client.PutAsJsonAsync(Url(host.Ws, $"/{first.Id}"),
            new UpdateBaseDomainRequest(true), TestJson.Options, Ct));

        Assert.True(updated.IsDefault);
        Assert.Equal([first.Id], (await ListAsync(host.Ws, host.Docker.Id)).Where(b => b.IsDefault).Select(b => b.Id));
    }

    [Fact]
    public async Task Delete_RemovesIt_DomainsMadeFromItStay()
    {
        var host = await HostAsync();
        var baseDomain = await CreateAsync(host, Unique("gone"));
        var app = await ApiAssert.Success<DockerAppResponse>(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Docker.Id, "shop", Compose, null), TestJson.Options, Ct));
        var domainsUrl = host.Ws.Url($"{DockerAppEndpoints.Group}/{app.Id}/domains");
        var made = await ApiAssert.Success<DockerDomainResponse>(await host.Ws.Client.PostAsync(domainsUrl + DockerAppDomainEndpoints.Generate, null, Ct));

        Assert.Equal(HttpStatusCode.NoContent, (await host.Ws.Client.DeleteAsync(Url(host.Ws, $"/{baseDomain.Id}"), Ct)).StatusCode);

        Assert.Empty(await ListAsync(host.Ws));
        var domains = await ApiAssert.Success<DockerDomainListResponse>(await host.Ws.Client.GetAsync(domainsUrl, Ct));
        Assert.Equal(made.Hostname, Assert.Single(domains.Domains).Hostname);
    }

    [Fact]
    public async Task UpdateDeleteCheck_UnknownOrOtherWorkspace_ReturnsNotFound()
    {
        var host = await HostAsync(detect: false);
        var created = await CreateAsync(host, Unique("mine"));
        var stranger = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await stranger.Client.PutAsJsonAsync(Url(stranger, $"/{created.Id}"), new UpdateBaseDomainRequest(true), TestJson.Options, Ct),
            HttpStatusCode.NotFound, BaseDomainErrors.Codes.NotFound);
        await ApiAssert.Error(await stranger.Client.DeleteAsync(Url(stranger, $"/{created.Id}"), Ct), HttpStatusCode.NotFound, BaseDomainErrors.Codes.NotFound);
        await ApiAssert.Error(await stranger.Client.PostAsync(Url(stranger, $"/{created.Id}/check"), null, Ct),
            HttpStatusCode.NotFound, BaseDomainErrors.Codes.NotFound);
        Assert.Empty(await ListAsync(stranger));
        Assert.Single(await ListAsync(host.Ws));
    }

    [Fact]
    public async Task Generate_WithDefaultBaseDomain_RealHttpsName_ThenTaken()
    {
        var host = await HostAsync();
        var name = Unique("gen");
        await CreateAsync(host, name);
        var app = await ApiAssert.Success<DockerAppResponse>(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Docker.Id, "shop", Compose, null), TestJson.Options, Ct));
        var generateUrl = host.Ws.Url($"{DockerAppEndpoints.Group}/{app.Id}/domains{DockerAppDomainEndpoints.Generate}");

        var domain = await ApiAssert.Success<DockerDomainResponse>(await host.Ws.Client.PostAsync(generateUrl, null, Ct));

        Assert.Equal("shop." + name, domain.Hostname);
        Assert.True(domain.Https);
        Assert.False(domain.Generated);
        Assert.Equal("web", domain.Service);
        // The same name again: already routed.
        await ApiAssert.Error(await host.Ws.Client.PostAsync(generateUrl, null, Ct), HttpStatusCode.Conflict, DomainErrors.Codes.Taken);
    }

    [Fact]
    public async Task GenerateTest_WithDefaultBaseDomain_StillMakesAnHttpOnlySslipName()
    {
        var host = await HostAsync();
        await CreateAsync(host, Unique("gen"));
        var app = await ApiAssert.Success<DockerAppResponse>(await host.Ws.Client.PostAsJsonAsync(host.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Docker.Id, "shop", Compose, null), TestJson.Options, Ct));
        var generateUrl = host.Ws.Url($"{DockerAppEndpoints.Group}/{app.Id}/domains{DockerAppDomainEndpoints.Generate}");

        var test = await ApiAssert.Success<DockerDomainResponse>(await host.Ws.Client.PostAsync($"{generateUrl}?test=true", null, Ct));
        var fromBase = await ApiAssert.Success<DockerDomainResponse>(await host.Ws.Client.PostAsync(generateUrl, null, Ct));

        Assert.StartsWith("shop-", test.Hostname, StringComparison.Ordinal);
        Assert.EndsWith($"{FakeDockerDaemon.PublicIpv4.Replace('.', '-')}{TimeOps.Domains.Entities.Hostname.SslipSuffix}", test.Hostname, StringComparison.Ordinal);
        Assert.False(test.Https);
        Assert.True(test.Generated);
        Assert.True(fromBase.Https);
        Assert.False(fromBase.Generated);
    }
}
