using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Configs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class LoginTests
{
    private const string WrongPassword = "Wrong-Passw0rd!";
    private const string Expires = "expires=";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A factory whose admin exists (setup done) and a fresh, anonymous client.</summary>
    private static async Task<(TimeOpsApiFactory Api, HttpClient Client)> StartAsync()
    {
        var api = new TimeOpsApiFactory();
        await api.CreateSignedInClientAsync();
        return (api, api.CreateClient());
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password, bool rememberMe = false) =>
        client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(email, password, rememberMe), Ct);

    private static string AuthCookie(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthConfig.CookieName + "=", StringComparison.Ordinal));

    [Fact]
    public async Task Login_Valid_ReturnsUserAndCookie()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        var user = await ApiAssert.Success<CurrentUserResponse>(
            await LoginAsync(client, TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword));

        Assert.Contains(Roles.SystemAdmin, user.Roles);
        var me = await ApiAssert.Success<CurrentUserResponse>(await client.GetAsync(AuthRoutes.Me, Ct));
        Assert.Equal(user.Id, me.Id);
    }

    [Fact]
    public async Task Login_WrongPassword_ReturnsInvalidCredentials()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        await ApiAssert.Error(await LoginAsync(client, TimeOpsApiFactory.AdminEmail, WrongPassword),
            HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);
    }

    [Fact]
    public async Task Login_UnknownEmail_ReturnsSameError()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        var wrongPassword = await ApiAssert.Error(await LoginAsync(client, TimeOpsApiFactory.AdminEmail, WrongPassword),
            HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);
        var unknown = await ApiAssert.Error(await LoginAsync(client, "nobody@timeops.test", WrongPassword),
            HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);

        Assert.Equal(wrongPassword.Message, unknown.Message);
    }

    [Fact]
    public async Task Login_EmailCaseAndSpaces_Succeeds()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        await ApiAssert.Success<CurrentUserResponse>(
            await LoginAsync(client, $"  {TimeOpsApiFactory.AdminEmail.ToUpperInvariant()} ", TimeOpsApiFactory.AdminPassword));
    }

    [Fact]
    public async Task Login_FiveFailures_LocksOut()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        for (var attempt = 0; attempt < 5; attempt++)
            await ApiAssert.Error(await LoginAsync(client, TimeOpsApiFactory.AdminEmail, WrongPassword),
                HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);

        await ApiAssert.Error(await LoginAsync(client, TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword),
            HttpStatusCode.Forbidden, AuthErrors.Codes.LockedOut);
    }

    [Fact]
    public async Task Login_RememberMe_SetsPersistentCookie()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        var persistent = await LoginAsync(client, TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword, rememberMe: true);
        var session = await LoginAsync(api.CreateClient(), TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword);

        Assert.Contains(Expires, AuthCookie(persistent), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Expires, AuthCookie(session), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Logout_ThenMe_ReturnsUnauthorized()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;
        await ApiAssert.Success<CurrentUserResponse>(
            await LoginAsync(client, TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword));

        var logout = await client.PostAsync(AuthRoutes.Logout, content: null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        await ApiAssert.Error(await client.GetAsync(AuthRoutes.Me, Ct), HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);
    }

    [Fact]
    public async Task Login_EmptyFields_ReturnsValidation()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        var error = await ApiAssert.Error(await LoginAsync(client, "", ""),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.True(error.Details!.ContainsKey("email"));
        Assert.True(error.Details!.ContainsKey("password"));
    }

    [Fact]
    public async Task Login_ParallelFailures_StillLockOut()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        // Concurrent wrong attempts must all count (Identity's concurrency stamp would otherwise drop increments).
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            LoginAsync(api.CreateClient(), TimeOpsApiFactory.AdminEmail, WrongPassword)));

        await ApiAssert.Error(await LoginAsync(client, TimeOpsApiFactory.AdminEmail, TimeOpsApiFactory.AdminPassword),
            HttpStatusCode.Forbidden, AuthErrors.Codes.LockedOut);
    }

    [Fact]
    public async Task Logout_Anonymous_ReturnsNoContent()
    {
        var (api, client) = await StartAsync();
        await using var _ = api;

        // An expired session must still be able to "sign out" (the UI then goes to /login).
        var response = await client.PostAsync(AuthRoutes.Logout, content: null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData("same-site")]
    [InlineData("cross-site")]
    public async Task UnsafeRequest_FromAnotherOrigin_ReturnsForbidden(string fetchSite)
    {
        var (api, _) = await StartAsync();
        await using var __ = api;
        var client = await api.CreateSignedInClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthRoutes.Logout);
        request.Headers.Add("Sec-Fetch-Site", fetchSite);

        await ApiAssert.Error(await client.SendAsync(request, Ct), HttpStatusCode.Forbidden, CommonErrors.Codes.Forbidden);
    }

    [Fact]
    public async Task UnsafeRequest_SameOrigin_IsAllowed()
    {
        var (api, _) = await StartAsync();
        await using var __ = api;
        var client = await api.CreateSignedInClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthRoutes.Logout);
        request.Headers.Add("Sec-Fetch-Site", "same-origin");

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(request, Ct)).StatusCode);
    }
}
