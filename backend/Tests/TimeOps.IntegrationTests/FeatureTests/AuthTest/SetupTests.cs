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

/// <summary>"No user exists yet" is global state: every test starts its own factory (own database).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SetupTests
{
    private const string Email = "owner@timeops.test";
    private const string Password = "Owner-Passw0rd!";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Status_EmptyDatabase_NeedsSetup()
    {
        await using var api = new TimeOpsApiFactory();

        var status = await ApiAssert.Success<SetupStatusResponse>(await api.CreateClient().GetAsync(AuthRoutes.Setup, Ct));

        Assert.True(status.NeedsSetup);
    }

    [Fact]
    public async Task Complete_Valid_CreatesSystemAdminAndSignsIn()
    {
        await using var api = new TimeOpsApiFactory();
        var client = api.CreateClient();

        var response = await client.PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest(Email, Password), Ct);

        var user = await ApiAssert.Success<CurrentUserResponse>(response);
        Assert.Equal(Email, user.Email);
        Assert.Equal([Roles.SystemAdmin], user.Roles);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(AuthConfig.CookieName + "=", StringComparison.Ordinal));

        var me = await ApiAssert.Success<CurrentUserResponse>(await client.GetAsync(AuthRoutes.Me, Ct));
        Assert.Equal(user.Id, me.Id);

        var status = await ApiAssert.Success<SetupStatusResponse>(await client.GetAsync(AuthRoutes.Setup, Ct));
        Assert.False(status.NeedsSetup);
    }

    [Fact]
    public async Task Complete_Twice_ReturnsConflict()
    {
        await using var api = new TimeOpsApiFactory();
        await ApiAssert.Success<CurrentUserResponse>(
            await api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest(Email, Password), Ct));

        var second = await api.CreateClient().PostAsJsonAsync(
            AuthRoutes.Setup, new SetupRequest("intruder@timeops.test", Password), Ct);

        await ApiAssert.Error(second, HttpStatusCode.Conflict, AuthErrors.Codes.SetupCompleted);
    }

    /// <summary>The first email follows the display-text rule too (SEC-54).</summary>
    [Fact]
    public async Task Complete_EmailWithTextDirectionCharacter_ReturnsValidation()
    {
        await using var api = new TimeOpsApiFactory();

        var response = await api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest("owner\u202Emoc@timeops.test", Password), Ct);

        var error = await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Equal(["email"], error.Details!.Keys);
    }

    [Fact]
    public async Task Complete_ShortPassword_ReturnsValidation()
    {
        await using var api = new TimeOpsApiFactory();

        var response = await api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest(Email, "Ab1!"), Ct);

        var error = await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.True(error.Details!.ContainsKey("password"));
    }

    [Fact]
    public async Task Complete_InvalidEmail_ReturnsValidation()
    {
        await using var api = new TimeOpsApiFactory();

        var response = await api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest("not-an-email", Password), Ct);

        var error = await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.True(error.Details!.ContainsKey("email"));
    }

    [Fact]
    public async Task Complete_WeakPasswordByIdentityRules_ReturnsValidation()
    {
        await using var api = new TimeOpsApiFactory();

        // Long enough for the validator, but Identity requires a digit, upper case and a symbol.
        var response = await api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest(Email, "alllowercase"), Ct);

        var error = await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.True(error.Details!.ContainsKey("password"));
    }

    [Fact]
    public async Task Setup_Concurrent_OnlyOneSucceeds()
    {
        await using var api = new TimeOpsApiFactory();

        var responses = await Task.WhenAll(
            api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest("a@timeops.test", Password), Ct),
            api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest("b@timeops.test", Password), Ct));

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order());
    }

    [Theory]
    [InlineData("o'brien@timeops.test")]
    [InlineData("müller@timeops.test")]
    public async Task Complete_ValidEmailWithSpecialCharacters_Succeeds(string email)
    {
        await using var api = new TimeOpsApiFactory();

        var user = await ApiAssert.Success<CurrentUserResponse>(
            await api.CreateClient().PostAsJsonAsync(AuthRoutes.Setup, new SetupRequest(email, Password), Ct));

        Assert.Equal(email, user.Email);
    }
}
