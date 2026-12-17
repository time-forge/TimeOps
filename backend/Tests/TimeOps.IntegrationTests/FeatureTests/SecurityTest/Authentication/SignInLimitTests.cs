using System.Net;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Authentication;

/// <summary>
/// docs/security.md SEC-21: sign-in attempts are limited per client address, by the system rule a new install starts with.
/// Each test uses addresses of its own.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SignInLimitTests(SecurityRuleFactory api) : IClassFixture<SecurityRuleFactory>
{
    private static readonly int Limit = SystemSecurityRules.SignIn.Definition.RateLimit!.PermitLimit;

    private async Task UseUpLimitAsync(string peer)
    {
        for (var i = 0; i < Limit; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await api.SignInAsync(peer)).StatusCode);
    }

    [Fact]
    public void SystemRule_NamesTheSignInEndpoint() => Assert.Equal(AuthRoutes.Login, SystemSecurityRules.SignInPath);

    [Fact]
    public async Task SignIn_OverTheLimit_IsRefusedWithRetryAfter()
    {
        const string client = "203.0.113.1";
        await UseUpLimitAsync(client);

        var response = await api.SignInAsync(client);

        await ApiAssert.Error(response, HttpStatusCode.TooManyRequests, SecurityRuleErrors.Codes.RateLimited);
        var retryAfter = response.Headers.RetryAfter?.Delta;
        Assert.NotNull(retryAfter);
        Assert.InRange(retryAfter.Value.TotalSeconds, 1, 60);
        // Neither another spelling of the path nor another endpoint: the same counter, and only this endpoint.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.SignInAsync(client, path: "/API/v1/Auth/Login/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(AuthRoutes.Setup, client)).StatusCode);
    }

    [Fact]
    public async Task SignIn_FromAnotherAddress_IsNotAffected()
    {
        await UseUpLimitAsync("203.0.113.2");

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SignInAsync("203.0.113.3")).StatusCode);
    }

    [Fact]
    public async Task SignIn_WithChangingForwardedHeader_IsStillCounted()
    {
        // The client calls the port directly and claims another address each time (SEC-10).
        const string client = "203.0.113.4";
        for (var i = 1; i <= Limit; i++) await api.SignInAsync(client, forwardedFor: $"192.0.2.{i}");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.SignInAsync(client, forwardedFor: "192.0.2.200")).StatusCode);
    }

    [Fact]
    public async Task SignIn_BehindTheProxy_CountsEachClientNotTheProxy()
    {
        const string client = "203.0.113.5";
        for (var i = 0; i < Limit; i++) await api.SignInAsync(SecurityRuleFactory.Proxy, forwardedFor: client);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.SignInAsync(SecurityRuleFactory.Proxy, forwardedFor: client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SignInAsync(SecurityRuleFactory.Proxy, forwardedFor: "203.0.113.6")).StatusCode);
    }

    [Fact]
    public async Task SignIn_FromOneIPv6Network_IsCountedTogether()
    {
        // One customer usually holds a whole /64 and could use a new address for every attempt.
        for (var i = 1; i <= Limit; i++) await api.SignInAsync($"2001:db8:1:1::{i}");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.SignInAsync("2001:db8:1:1::ffff")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SignInAsync("2001:db8:1:2::1")).StatusCode);
    }
}
