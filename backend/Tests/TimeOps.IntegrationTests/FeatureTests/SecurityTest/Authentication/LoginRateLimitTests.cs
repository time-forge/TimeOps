using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Settings;
using TimeOps.Contracts.Auth;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Authentication;

/// <summary>docs/security.md SEC-21: sign-in attempts are limited per client address. Each test uses addresses of its own.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class LoginRateLimitTests(LoginRateLimitTests.LimitedFactory api) : IClassFixture<LoginRateLimitTests.LimitedFactory>
{
    private const int Limit = LoginRateLimitOptions.MinPermitLimit;
    private const string ProxyNetwork = "172.20.0.0/16";
    private const string Proxy = "172.20.0.3";
    private const string LoginRoute = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Login;
    private const string SetupRoute = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Setup;
    private const string PermitLimitKey = LoginRateLimitOptions.SectionName + ":" + nameof(LoginRateLimitOptions.PermitLimit);
    private const string WindowKey = LoginRateLimitOptions.SectionName + ":" + nameof(LoginRateLimitOptions.WindowSeconds);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_OverTheLimit_IsRefusedWithRetryAfter()
    {
        const string client = "203.0.113.1";
        await UseUpLimitAsync(api, client);

        var response = await LoginAsync(api, client);

        await ApiAssert.Error(response, HttpStatusCode.TooManyRequests, AuthErrors.Codes.RateLimited);
        var retryAfter = response.Headers.RetryAfter?.Delta;
        Assert.NotNull(retryAfter);
        Assert.InRange(retryAfter.Value.TotalSeconds, 1, LoginRateLimitOptions.DefaultWindowSeconds);
    }

    [Fact]
    public async Task Login_FromAnotherAddress_IsNotAffected()
    {
        await UseUpLimitAsync(api, "203.0.113.2");

        var response = await LoginAsync(api, "203.0.113.3");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithChangingForwardedHeader_IsStillCounted()
    {
        // The client calls the port directly and claims another address each time (SEC-10).
        const string client = "203.0.113.4";
        for (var i = 1; i <= Limit; i++) await LoginAsync(api, client, forwardedFor: $"192.0.2.{i}");

        var response = await LoginAsync(api, client, forwardedFor: "192.0.2.200");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Login_BehindTheProxy_CountsEachClientNotTheProxy()
    {
        const string client = "203.0.113.5";
        for (var i = 0; i < Limit; i++) await LoginAsync(api, Proxy, forwardedFor: client);

        var same = await LoginAsync(api, Proxy, forwardedFor: client);
        var other = await LoginAsync(api, Proxy, forwardedFor: "203.0.113.6");

        Assert.Equal(HttpStatusCode.TooManyRequests, same.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, other.StatusCode);
    }

    [Fact]
    public async Task Login_FromOneIPv6Network_IsCountedTogether()
    {
        // One customer usually holds a whole /64 and could use a new address for every attempt.
        for (var i = 1; i <= Limit; i++) await LoginAsync(api, $"2001:db8:1:1::{i}");

        var sameNetwork = await LoginAsync(api, "2001:db8:1:1::ffff");
        var otherNetwork = await LoginAsync(api, "2001:db8:1:2::1");

        Assert.Equal(HttpStatusCode.TooManyRequests, sameNetwork.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, otherNetwork.StatusCode);
    }

    [Fact]
    public async Task Login_IPv4MappedToIPv6_IsTheSameClient()
    {
        // A dual-stack socket reports IPv4 clients this way; they must not share one IPv6 network.
        await UseUpLimitAsync(api, "::ffff:203.0.113.7");

        var same = await LoginAsync(api, "203.0.113.7");
        var other = await LoginAsync(api, "::ffff:203.0.113.8");

        Assert.Equal(HttpStatusCode.TooManyRequests, same.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, other.StatusCode);
    }

    [Fact]
    public async Task OtherEndpoint_AfterTheLoginLimit_StillAnswers()
    {
        const string client = "203.0.113.9";
        await UseUpLimitAsync(api, client);
        await LoginAsync(api, client);

        using var http = Client(api, client);
        var response = await http.GetAsync(SetupRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_AfterTheSettingChanged_UsesTheNewLimit()
    {
        // The limit is read per request, so moving the setting to the database later needs no restart.
        const string client = "203.0.113.10";
        await using var own = new LimitedFactory();
        await UseUpLimitAsync(own, client);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(own, client)).StatusCode);

        own.Services.GetRequiredService<IOptions<LoginRateLimitOptions>>().Value.PermitLimit = Limit + 1;

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(own, client)).StatusCode);
    }

    [Fact]
    public void Defaults_WithoutConfiguration_AreValid()
    {
        var options = new LoginRateLimitOptions();

        Assert.True(options.IsValid());
        Assert.Equal(LoginRateLimitOptions.DefaultPermitLimit, options.PermitLimit);
        Assert.Equal(LoginRateLimitOptions.DefaultWindowSeconds, options.WindowSeconds);
    }

    [Theory]
    [InlineData(PermitLimitKey, "0")]
    [InlineData(PermitLimitKey, "1001")]
    [InlineData(WindowKey, "0")]
    [InlineData(WindowKey, "3601")]
    public async Task Start_WithInvalidLimit_Fails(string key, string value)
    {
        await using var invalid = new InvalidFactory(key, value);

        var error = Assert.ThrowsAny<Exception>(() => invalid.CreateClient());

        Assert.Contains(LoginRateLimitOptions.SectionName, error.ToString(), StringComparison.Ordinal);
    }

    private static async Task UseUpLimitAsync(TimeOpsApiFactory factory, string peer)
    {
        for (var i = 0; i < Limit; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(factory, peer)).StatusCode);
    }

    /// <summary>An attempt on an unknown account, so the account lockout never plays a part.</summary>
    private static async Task<HttpResponseMessage> LoginAsync(TimeOpsApiFactory factory, string peer, string? forwardedFor = null)
    {
        using var http = Client(factory, peer);
        if (forwardedFor is not null) http.DefaultRequestHeaders.Add(ForwardedHeadersDefaults.XForwardedForHeaderName, forwardedFor);
        return await http.PostAsJsonAsync(LoginRoute, new LoginRequest("nobody@timeops.test", "Wrong-Passw0rd!", RememberMe: false), Ct);
    }

    /// <summary>A client whose TCP address is <paramref name="peer"/>.</summary>
    private static HttpClient Client(TimeOpsApiFactory factory, string peer) =>
        new(factory.Server.CreateHandler(context => context.Connection.RemoteIpAddress = IPAddress.Parse(peer)))
        {
            BaseAddress = factory.Server.BaseAddress,
        };

    public sealed class LimitedFactory : TimeOpsApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(PermitLimitKey, Limit.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting(ProxyTrustOptions.TrustedProxiesSetting, ProxyNetwork);
        }
    }

    private sealed class InvalidFactory(string key, string value) : TimeOpsApiFactory
    {
        protected override bool DropsDatabaseOnDispose => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(key, value);
        }
    }
}
