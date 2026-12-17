using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Net.Http.Headers;
using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Auth;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Network;

/// <summary>
/// docs/security.md SEC-10: <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c> count only when the connection comes from a
/// network in <c>Network:TrustedProxies</c>.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ForwardedHeadersTests(ForwardedHeadersTests.BehindProxyFactory api)
    : IClassFixture<ForwardedHeadersTests.BehindProxyFactory>
{
    private const string ProxyNetwork = "172.20.0.0/16";
    private const string CdnNetwork = "198.51.100.0/24";
    private const string Proxy = "172.20.0.3";
    private const string ProxyMappedToIPv6 = "::ffff:172.20.0.3";
    private const string Cdn = "198.51.100.7";
    private const string Outsider = "203.0.113.9";
    private const string Client = "192.0.2.44";
    private const string SpoofedClient = "192.0.2.99";

    private const string Https = "https";
    private const string PublicHost = "timeops.example.com";
    private const string LoginRoute = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Login;
    private const string SecureAttribute = "; secure";

    /// <summary>The host setting behind <c>ASPNETCORE_FORWARDEDHEADERS_ENABLED</c>, which older installs set.</summary>
    private const string FrameworkSwitch = "FORWARDEDHEADERS_ENABLED";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Proxy)]
    [InlineData(ProxyMappedToIPv6)]
    public async Task Request_FromTrustedProxy_UsesTheForwardedClientAndScheme(string peer)
    {
        var context = await SendAsync(api, peer, Client, Https);

        Assert.Equal(IPAddress.Parse(Client), context.Connection.RemoteIpAddress);
        Assert.True(context.Request.IsHttps);
    }

    [Fact]
    public async Task Request_FromOutsider_IgnoresForwardedHeaders()
    {
        var context = await SendAsync(api, Outsider, SpoofedClient, Https);

        Assert.Equal(IPAddress.Parse(Outsider), context.Connection.RemoteIpAddress);
        Assert.False(context.Request.IsHttps);
    }

    [Fact]
    public async Task Request_ThroughProxyWithSpoofedEntry_UsesTheAddressTheProxyAdded()
    {
        var context = await SendAsync(api, Proxy, $"{SpoofedClient}, {Client}", Https);

        Assert.Equal(IPAddress.Parse(Client), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task Request_ThroughTwoTrustedProxies_UsesTheClientBeforeThem()
    {
        var context = await SendAsync(api, Proxy, $"{Client}, {Cdn}", Https);

        Assert.Equal(IPAddress.Parse(Client), context.Connection.RemoteIpAddress);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Request_WithNoTrustedProxy_IgnoresForwardedHeaders(bool frameworkSwitch)
    {
        // An empty list must trust nobody, also on an older install that still sets the framework's own switch.
        await using var direct = new DirectFactory(frameworkSwitch);

        var context = await SendAsync(direct, Proxy, SpoofedClient, Https);

        Assert.Equal(IPAddress.Parse(Proxy), context.Connection.RemoteIpAddress);
        Assert.False(context.Request.IsHttps);
    }

    [Theory]
    [InlineData(Proxy, true)]
    [InlineData(Outsider, false)]
    public async Task Login_MarksTheCookieSecure_OnlyWhenATrustedProxySaysHttps(string peer, bool secure)
    {
        await api.CreateSignedInClientAsync(); // the admin exists
        using var client = new HttpClient(api.Server.CreateHandler(context => context.Connection.RemoteIpAddress = IPAddress.Parse(peer)));
        client.BaseAddress = api.Server.BaseAddress;
        client.DefaultRequestHeaders.Add(ForwardedHeadersDefaults.XForwardedProtoHeaderName, Https);

        var response = await client.PostAsJsonAsync(LoginRoute,
            new LoginRequest(TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword, RememberMe: false), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var name = secure ? SessionCookieManager.HostPrefix + AuthConfig.CookieName : AuthConfig.CookieName;
        var cookie = Assert.Single(response.Headers.GetValues(HeaderNames.SetCookie),
            c => c.StartsWith(name + "=", StringComparison.Ordinal));
        Assert.Equal(secure, cookie.Contains(SecureAttribute, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("not-a-network")]
    [InlineData("172.20.0.3")]
    [InlineData("172.20.0.0/16,oops")]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    public async Task Start_WithInvalidTrustedProxies_Fails(string value)
    {
        await using var invalid = new InvalidFactory(value);

        var error = Assert.ThrowsAny<Exception>(() => invalid.CreateClient());

        Assert.Contains(ProxyTrustOptions.TrustedProxiesSetting, error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("deploy/docker/install.sh")]
    [InlineData("deploy/k8s/timeops.yaml")]
    public void DeployFile_SetsTrustedProxies_NotTheFrameworkSwitch(string file)
    {
        // Shell and YAML cannot reference the constant: renaming the setting without them fails here.
        var text = ReadRepositoryFile(file);

        Assert.Contains(ProxyTrustOptions.TrustedProxiesSetting.Replace(":", "__", StringComparison.Ordinal), text, StringComparison.Ordinal);
        Assert.DoesNotContain(FrameworkSwitch, text, StringComparison.Ordinal);
    }

    private static string ReadRepositoryFile(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new InvalidOperationException($"{relativePath} not found above {AppContext.BaseDirectory}.");
    }

    /// <summary>One request whose TCP peer is <paramref name="peer"/>; the returned context shows what the Api made of it.</summary>
    private static Task<HttpContext> SendAsync(
        TimeOpsApiFactory factory, string peer, string forwardedFor, string forwardedProto) =>
        factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            context.Request.Method = HttpMethods.Get;
            context.Request.Scheme = Uri.UriSchemeHttp;
            context.Request.Host = new HostString(PublicHost);
            context.Request.Path = ApiRoutes.Liveness;
            context.Request.Headers[ForwardedHeadersDefaults.XForwardedForHeaderName] = forwardedFor;
            context.Request.Headers[ForwardedHeadersDefaults.XForwardedProtoHeaderName] = forwardedProto;
        }, Ct);

    /// <summary>An Api behind a proxy and a CDN, both trusted.</summary>
    public sealed class BehindProxyFactory : TimeOpsApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(ProxyTrustOptions.TrustedProxiesSetting, $"{ProxyNetwork}, {CdnNetwork}");
        }
    }

    /// <summary>An Api reached on its port: no trusted proxy.</summary>
    private sealed class DirectFactory(bool frameworkSwitch) : TimeOpsApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            if (frameworkSwitch) builder.UseSetting(FrameworkSwitch, "true");
        }
    }

    private sealed class InvalidFactory(string trustedProxies) : TimeOpsApiFactory
    {
        protected override bool DropsDatabaseOnDispose => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(ProxyTrustOptions.TrustedProxiesSetting, trustedProxies);
        }
    }
}
