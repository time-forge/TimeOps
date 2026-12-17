using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TimeOps.Api.Configs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Extensions;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

/// <summary>The signed-in user changes their own password. Each test has its own factory: the admin's password changes.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ChangePasswordTests
{
    private const string NewPassword = "N3w-Passw0rd!";
    private const string WrongPassword = "Wrong-Passw0rd!";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string current, string next) =>
        client.PutAsJsonAsync(AuthRoutes.Password, new ChangePasswordRequest(current, next), Ct);

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string password, bool rememberMe = false) =>
        client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(TimeOpsApiFactory.AdminEmail, password, rememberMe), Ct);

    [Fact]
    public async Task Change_KeepsThisSession_EndsTheOthers_AndAudits()
    {
        await using var api = new TimeOpsApiFactory();
        await api.CreateSignedInClientAsync();
        // Signed in here rather than by the factory: these clients keep the renewed cookie, like a browser.
        var (client, other) = (api.CreateClient(), api.CreateClient());
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(client, TimeOpsApiFactory.AdminPassword));
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(other, TimeOpsApiFactory.AdminPassword));
        // Check the stamp on every request instead of every 5 minutes.
        api.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value.ValidationInterval = TimeSpan.Zero;

        await ApiAssert.Success<CurrentUserResponse>(await ChangeAsync(client, TimeOpsApiFactory.AdminPassword, NewPassword));

        await ApiAssert.Success<CurrentUserResponse>(await client.GetAsync(AuthRoutes.Me, Ct));
        await ApiAssert.Error(await other.GetAsync(AuthRoutes.Me, Ct), HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);
        await ApiAssert.Error(await LoginAsync(api.CreateClient(), TimeOpsApiFactory.AdminPassword),
            HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api.CreateClient(), NewPassword));

        using var scope = api.Services.CreateScope();
        var audit = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .SingleAsync(e => e.Action == AuditActions.UserPasswordChange, Ct);
        Assert.Equal((AuditCategory.Auth, TimeOpsApiFactory.AdminEmail), (audit.Category, audit.TargetName));
        Assert.DoesNotContain(NewPassword, audit.Details ?? "", StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Change_KeepsRememberMe(bool rememberMe)
    {
        await using var api = new TimeOpsApiFactory();
        await api.CreateSignedInClientAsync();
        var client = api.CreateClient();
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(client, TimeOpsApiFactory.AdminPassword, rememberMe));

        var response = await ChangeAsync(client, TimeOpsApiFactory.AdminPassword, NewPassword);

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthConfig.CookieName + "=", StringComparison.Ordinal));
        Assert.Equal(rememberMe, cookie.Contains("expires=", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Change_WrongCurrent_Fails_AndLocksOutLikeSignIn()
    {
        await using var api = new TimeOpsApiFactory();
        var client = await api.CreateSignedInClientAsync();

        for (var i = 0; i < IdentitySetup.MaxFailedAccessAttempts; i++)
            await ApiAssert.Error(await ChangeAsync(client, WrongPassword, NewPassword), HttpStatusCode.BadRequest, AuthErrors.Codes.WrongPassword);

        await ApiAssert.Error(await ChangeAsync(client, TimeOpsApiFactory.AdminPassword, NewPassword),
            HttpStatusCode.Forbidden, AuthErrors.Codes.LockedOut);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("weakpassword")]
    [InlineData(TimeOpsApiFactory.AdminPassword)]
    public async Task Change_WeakOrSamePassword_IsAnErrorOnNewPassword(string next)
    {
        await using var api = new TimeOpsApiFactory();
        var client = await api.CreateSignedInClientAsync();

        var error = await ApiAssert.Error(await ChangeAsync(client, TimeOpsApiFactory.AdminPassword, next),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.True(error.Details!.ContainsKey("newPassword"));
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api.CreateClient(), TimeOpsApiFactory.AdminPassword));
    }

    [Fact]
    public async Task Change_Anonymous_ReturnsUnauthorized()
    {
        await using var api = new TimeOpsApiFactory();

        await ApiAssert.Error(await ChangeAsync(api.CreateClient(), TimeOpsApiFactory.AdminPassword, NewPassword),
            HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);
    }
}
