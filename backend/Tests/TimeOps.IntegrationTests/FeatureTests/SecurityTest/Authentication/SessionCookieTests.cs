using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using TimeOps.Api.Configs;
using TimeOps.Contracts.Auth;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Authentication;

/// <summary>
/// docs/security.md SEC-02: over HTTPS the session cookie is a <c>__Host-</c> cookie and the only one accepted; over plain
/// http it keeps its plain name.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SessionCookieTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string HostCookieName = SessionCookieManager.HostPrefix + AuthConfig.CookieName;
    private static readonly Uri HttpsAddress = new("https://timeops.example.com");
    private static readonly Uri HttpAddress = new("http://timeops.example.com");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_OverHttps_SetsAHostCookie()
    {
        var cookie = await LoginAsync(HttpsAddress);

        // What a browser requires of the prefix: Secure, Path=/ and no Domain.
        Assert.Equal(HostCookieName, cookie.Name.Value);
        Assert.True(cookie.Secure);
        Assert.Equal("/", cookie.Path.Value);
        Assert.False(cookie.Domain.HasValue);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Strict, cookie.SameSite);
        Assert.Equal(HttpStatusCode.OK, await GetMeAsync(HttpsAddress, HostCookieName, cookie.Value));
    }

    [Fact]
    public async Task Login_OverHttp_KeepsThePlainCookie()
    {
        var cookie = await LoginAsync(HttpAddress);

        Assert.Equal(AuthConfig.CookieName, cookie.Name.Value);
        Assert.False(cookie.Secure);
        Assert.Equal(HttpStatusCode.OK, await GetMeAsync(HttpAddress, AuthConfig.CookieName, cookie.Value));
    }

    [Fact]
    public async Task Request_OverHttpsWithThePlainCookie_IsNotSignedIn()
    {
        // A valid session under the name a sibling domain is able to set.
        var cookie = await LoginAsync(HttpsAddress);

        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(HttpsAddress, AuthConfig.CookieName, cookie.Value));
    }

    [Fact]
    public async Task Logout_OverHttps_RemovesTheHostCookie()
    {
        var session = await LoginAsync(HttpsAddress);
        using var client = Client(HttpsAddress);
        client.DefaultRequestHeaders.Add(HeaderNames.Cookie, $"{session.Name}={session.Value}");

        var response = await client.PostAsync(AuthRoutes.Logout, content: null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var removed = SessionCookie(response);
        Assert.Equal(HostCookieName, removed.Name.Value);
        Assert.True(removed.Expires < DateTimeOffset.UtcNow);
        // A browser ignores a removal that does not meet the rules of the prefix.
        Assert.True(removed.Secure);
        Assert.Equal("/", removed.Path.Value);
    }

    private HttpClient Client(Uri address) =>
        api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = address, HandleCookies = false });

    private async Task<SetCookieHeaderValue> LoginAsync(Uri address)
    {
        await api.CreateSignedInClientAsync(); // the admin exists
        using var client = Client(address);
        var response = await client.PostAsJsonAsync(AuthRoutes.Login,
            new LoginRequest(TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword, RememberMe: false), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return SessionCookie(response);
    }

    private static SetCookieHeaderValue SessionCookie(HttpResponseMessage response) =>
        Assert.Single(SetCookieHeaderValue.ParseList([.. response.Headers.GetValues(HeaderNames.SetCookie)]),
            c => c.Name.Value!.EndsWith(AuthConfig.CookieName, StringComparison.Ordinal));

    private async Task<HttpStatusCode> GetMeAsync(Uri address, string name, StringSegment value)
    {
        using var client = Client(address);
        client.DefaultRequestHeaders.Add(HeaderNames.Cookie, $"{name}={value}");
        return (await client.GetAsync(AuthRoutes.Me, Ct)).StatusCode;
    }
}
