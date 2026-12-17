using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Users;
using TimeOps.Contracts.Auth;
using TimeOps.Contracts.Users;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Security.TwoFactor;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Authentication;

/// <summary>docs/security.md SEC-22: a system admin turns off two-factor of a user who lost phone and recovery codes.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class TwoFactorResetTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Route = ApiRoutes.Prefix + UserEndpoints.Group;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, Guid userId) => client.DeleteAsync($"{Route}/{userId}/two-factor", Ct);

    private static void NoContent(HttpResponseMessage response) => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

    private Task<HttpResponseMessage> LoginAsync(User user, string? recoveryCode = null) =>
        api.CreateClient().PostAsJsonAsync(AuthRoutes.Login,
            new LoginRequest(user.Email!, ApiTokenRequests.UserPassword, false, null, recoveryCode), Ct);

    private static async Task<IReadOnlyList<string>> EnableAsync(HttpClient client)
    {
        var setup = await ApiAssert.Success<TwoFactorSetupResponse>(
            await client.PostAsJsonAsync(AuthRoutes.TwoFactorSetup, new ConfirmTwoFactorRequest(ApiTokenRequests.UserPassword), Ct));
        var code = Totp.Compute(setup.Key, Totp.StepAt(DateTime.UtcNow));
        return (await ApiAssert.Success<RecoveryCodesResponse>(
            await client.PostAsJsonAsync(AuthRoutes.TwoFactorEnable, new EnableTwoFactorRequest(code), Ct))).RecoveryCodes;
    }

    private static async Task<bool> IsOnAsync(HttpClient admin, Guid userId) =>
        (await ApiAssert.Success<List<UserResponse>>(await admin.GetAsync(Route, Ct))).Single(u => u.Id == userId).TwoFactorEnabled;

    private async Task<int> CountAsync<T>(Func<IQueryable<T>, IQueryable<T>> filter) where T : class
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await filter(scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<T>().AsNoTracking()).CountAsync(Ct);
    }

    private Task<int> CountAuditAsync(Guid userId) =>
        CountAsync<AuditEvent>(all => all.Where(e => e.Action == AuditActions.UserTwoFactorReset && e.TargetKey == userId.ToString()));

    [Fact]
    public async Task Reset_LetsTheUserInWithThePasswordAlone_AndEndsTheirSessions()
    {
        var admin = await api.CreateSignedInClientAsync();
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        Assert.False(await IsOnAsync(admin, user.Id));
        var codes = await EnableAsync(client);
        Assert.True(await IsOnAsync(admin, user.Id));
        await ApiAssert.Error(await LoginAsync(user), HttpStatusCode.Unauthorized, AuthErrors.Codes.TwoFactorRequired);
        api.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value.ValidationInterval = TimeSpan.Zero;
        await ApiAssert.Success<CurrentUserResponse>(await client.GetAsync(AuthRoutes.Me, Ct));

        NoContent(await ResetAsync(admin, user.Id));

        await ApiAssert.Error(await client.GetAsync(AuthRoutes.Me, Ct), HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);
        Assert.False(await IsOnAsync(admin, user.Id));
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(user));
        Assert.Equal(0, await CountAsync<UserTwoFactor>(all => all.Where(t => t.UserId == user.Id)));
        Assert.Equal(0, await CountAsync<UserRecoveryCode>(all => all.Where(c => c.UserId == user.Id)));
        Assert.Equal(RecoveryCodes.Count, codes.Count);
    }

    [Fact]
    public async Task Reset_TouchesOnlyThatUser()
    {
        var admin = await api.CreateSignedInClientAsync();
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        var (other, otherClient) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await EnableAsync(client);
        var otherCodes = await EnableAsync(otherClient);

        NoContent(await ResetAsync(admin, user.Id));

        Assert.True(await IsOnAsync(admin, other.Id));
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(other, otherCodes[0]));
    }

    [Fact]
    public async Task Reset_IsAuditedOnce_AndDoesNothingWhileTwoFactorIsOff()
    {
        var admin = await api.CreateSignedInClientAsync();
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);

        NoContent(await ResetAsync(admin, user.Id));
        Assert.Equal(0, await CountAuditAsync(user.Id));
        await EnableAsync(client);
        for (var i = 0; i < 2; i++) NoContent(await ResetAsync(admin, user.Id));

        Assert.Equal(1, await CountAuditAsync(user.Id));
    }

    [Fact]
    public async Task OwnOrUnknownUser_IsRefused_AndOnlySystemAdminsMayCall()
    {
        var admin = await api.CreateSignedInClientAsync();
        var me = await ApiAssert.Success<CurrentUserResponse>(await admin.GetAsync(AuthRoutes.Me, Ct));
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        var (other, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await EnableAsync(client);

        await ApiAssert.Error(await ResetAsync(admin, me.Id), HttpStatusCode.Conflict, UserErrors.Codes.OwnTwoFactor);
        await ApiAssert.Error(await ResetAsync(admin, Guid.NewGuid()), HttpStatusCode.NotFound, UserErrors.Codes.NotFound);
        // Neither for oneself nor for someone else: that would be a way around the code.
        foreach (var target in new[] { user.Id, other.Id })
            Assert.Equal(HttpStatusCode.Forbidden, (await ResetAsync(client, target)).StatusCode);
        Assert.True(await IsOnAsync(admin, user.Id));
    }
}
