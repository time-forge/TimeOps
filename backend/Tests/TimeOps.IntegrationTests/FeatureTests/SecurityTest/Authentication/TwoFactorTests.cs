using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TimeOps.Api.Commands;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Extensions;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Security.TwoFactor;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Authentication;

/// <summary>docs/security.md SEC-22: codes of an authenticator app at sign-in. Each test has its own factory.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class TwoFactorTests
{
    private const string Password = TimeOpsApiFactory.AdminPassword;
    private const string NewPassword = "N3w-Passw0rd!";
    private const string WrongPassword = "Wrong-Passw0rd!";
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(Totp.StepSeconds);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An Api with a clock of its own and the admin signed in like in a browser (renewed cookies are kept).</summary>
    private sealed class Setup(TimeOpsApiFactory api, FakeTime time, HttpClient client) : IAsyncDisposable
    {
        public TimeOpsApiFactory Api => api;
        public FakeTime Time => time;
        public HttpClient Client => client;

        public static async Task<Setup> StartAsync()
        {
            var time = new FakeTime(DateTime.UtcNow);
            var api = TimeOpsApiFactory.WithServices(s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(time)));
            await api.CreateSignedInClientAsync();
            var setup = new Setup(api, time, api.CreateClient());
            await ApiAssert.Success<CurrentUserResponse>(await setup.LoginAsync(client: setup.Client));
            return setup;
        }

        public string Code(string key) => Totp.Compute(key, Totp.StepAt(Time.GetUtcNow().UtcDateTime));

        /// <summary>A code no step near now has.</summary>
        public string WrongCode(string key)
        {
            var now = Totp.StepAt(Time.GetUtcNow().UtcDateTime);
            var near = Enumerable.Range(-2, 5).Select(i => Totp.Compute(key, now + i)).ToHashSet();
            return Enumerable.Range(0, 10).Select(i => i.ToString("D6")).First(code => !near.Contains(code));
        }

        public Task<HttpResponseMessage> LoginAsync(
            string? code = null, string? recoveryCode = null, string password = Password, HttpClient? client = null) =>
            (client ?? Api.CreateClient()).PostAsJsonAsync(AuthRoutes.Login,
                new LoginRequest(TimeOpsApiFactory.AdminEmail, password, false, code, recoveryCode), Ct);

        public Task<HttpResponseMessage> PostAsync<T>(string route, T body) => Client.PostAsJsonAsync(route, body, Ct);

        public async Task<string> BeginAsync(string? code = null, string? recoveryCode = null) =>
            (await ApiAssert.Success<TwoFactorSetupResponse>(
                await PostAsync(AuthRoutes.TwoFactorSetup, new ConfirmTwoFactorRequest(Password, code, recoveryCode)))).Key;

        /// <summary>Two-factor on, and the code that confirmed it out of the way.</summary>
        public async Task<(string Key, IReadOnlyList<string> Codes)> EnableAsync()
        {
            var key = await BeginAsync();
            var enabled = await ApiAssert.Success<RecoveryCodesResponse>(
                await PostAsync(AuthRoutes.TwoFactorEnable, new EnableTwoFactorRequest(Code(key))));
            Time.Advance(Step);
            return (key, enabled.RecoveryCodes);
        }

        public async Task<TwoFactorStatusResponse> StatusAsync() =>
            await ApiAssert.Success<TwoFactorStatusResponse>(await Client.GetAsync(AuthRoutes.TwoFactor, Ct));

        public async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
        {
            await using var scope = Api.Services.CreateAsyncScope();
            return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        }

        public Task<int> AuditCountAsync(string action) =>
            QueryAsync(db => db.Set<AuditEvent>().CountAsync(e => e.Action == action, Ct));

        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    private static Task Required(HttpResponseMessage response) =>
        ApiAssert.Error(response, HttpStatusCode.Unauthorized, AuthErrors.Codes.TwoFactorRequired);

    private static Task Invalid(HttpResponseMessage response) =>
        ApiAssert.Error(response, HttpStatusCode.Unauthorized, AuthErrors.Codes.TwoFactorInvalid);

    private static Task WrongCode(HttpResponseMessage response) =>
        ApiAssert.Error(response, HttpStatusCode.BadRequest, AuthErrors.Codes.WrongCode);

    private static Task LockedOut(HttpResponseMessage response) =>
        ApiAssert.Error(response, HttpStatusCode.Forbidden, AuthErrors.Codes.LockedOut);

    private static Task SignedIn(HttpResponseMessage response) => ApiAssert.Success<CurrentUserResponse>(response);

    [Fact]
    public async Task Login_WithTwoFactorOn_NeedsACodeOfTheApp()
    {
        await using var s = await Setup.StartAsync();
        var (key, codes) = await s.EnableAsync();

        Assert.Equal(RecoveryCodes.Count, codes.Count);
        await Required(await s.LoginAsync());
        await Invalid(await s.LoginAsync(s.WrongCode(key)));
        await SignedIn(await s.LoginAsync(s.Code(key)));
        var status = await s.StatusAsync();
        Assert.True(status.Enabled);
        Assert.NotNull(status.EnabledAt);
        Assert.Equal(RecoveryCodes.Count, status.RecoveryCodesLeft);
        Assert.Equal(1, await s.AuditCountAsync(AuditActions.UserTwoFactorEnable));
    }

    [Fact]
    public async Task Login_WrongPassword_DoesNotSayThatACodeIsNeeded()
    {
        await using var s = await Setup.StartAsync();
        var (key, _) = await s.EnableAsync();

        await ApiAssert.Error(await s.LoginAsync(s.Code(key), password: WrongPassword),
            HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);
    }

    [Fact]
    public async Task Login_WithACodeThatWasUsed_IsRefused()
    {
        await using var s = await Setup.StartAsync();
        var (key, _) = await s.EnableAsync();
        var code = s.Code(key);

        await SignedIn(await s.LoginAsync(code));
        await Invalid(await s.LoginAsync(code));

        s.Time.Advance(Step);
        await SignedIn(await s.LoginAsync(s.Code(key)));
    }

    /// <summary>The database decides, not a check in memory: two requests at once, also of two processes.</summary>
    [Fact]
    public async Task UsingACode_AtTheSameMoment_WorksOnce()
    {
        await using var s = await Setup.StartAsync();
        var (key, codes) = await s.EnableAsync();
        var userId = await s.QueryAsync(db => db.Users.Select(u => u.Id).SingleAsync(Ct));
        var step = Totp.StepAt(s.Time.GetUtcNow().UtcDateTime);

        async Task<int> WinnersAsync(Func<ITwoFactorRepository, Task<bool>> use) =>
            (await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
            {
                await using var scope = s.Api.Services.CreateAsyncScope();
                return await use(scope.ServiceProvider.GetRequiredService<ITwoFactorRepository>());
            }))).Count(won => won);

        Assert.Equal(1, await WinnersAsync(r => r.TryUseStepAsync(userId, step, Ct)));
        Assert.Equal(1, await WinnersAsync(r => r.TryUseRecoveryCodeAsync(userId, RecoveryCodes.Hash(codes[0]), DateTime.UtcNow, Ct)));
    }

    [Fact]
    public async Task Login_WithARecoveryCode_WorksOnceHoweverItIsTyped()
    {
        await using var s = await Setup.StartAsync();
        var (_, codes) = await s.EnableAsync();

        await SignedIn(await s.LoginAsync(recoveryCode: codes[0].ToLowerInvariant().Replace("-", " ")));
        await Invalid(await s.LoginAsync(recoveryCode: codes[0]));
        await SignedIn(await s.LoginAsync(recoveryCode: codes[1]));

        Assert.Equal(RecoveryCodes.Count - 2, (await s.StatusAsync()).RecoveryCodesLeft);
        Assert.Equal(2, await s.AuditCountAsync(AuditActions.UserRecoveryCodeUse));
    }

    [Fact]
    public async Task Login_WithBothCodes_IsAValidationError()
    {
        await using var s = await Setup.StartAsync();
        var (key, codes) = await s.EnableAsync();

        await ApiAssert.Error(await s.LoginAsync(s.Code(key), codes[0]), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task WrongCodes_LockTheAccount_EvenWithTheRightPasswordInBetween()
    {
        await using var s = await Setup.StartAsync();
        var (key, _) = await s.EnableAsync();

        for (var i = 0; i < IdentitySetup.MaxFailedAccessAttempts; i++)
        {
            await Required(await s.LoginAsync()); // must not clear the count
            await Invalid(await s.LoginAsync(s.WrongCode(key)));
        }

        await LockedOut(await s.LoginAsync(s.Code(key)));
    }

    /// <summary>Changing the password asks for no code, so it must not clear the count of wrong codes either.</summary>
    [Fact]
    public async Task WrongCodes_OfAStolenSession_LockTheAccount_EvenWithAPasswordChangeInBetween()
    {
        await using var s = await Setup.StartAsync();
        var (key, _) = await s.EnableAsync();
        var current = Password;

        for (var i = 0; i < IdentitySetup.MaxFailedAccessAttempts; i++)
        {
            await WrongCode(await s.PostAsync(AuthRoutes.TwoFactorDisable, new ConfirmTwoFactorRequest(current, s.WrongCode(key))));
            if (i == IdentitySetup.MaxFailedAccessAttempts - 1) break;
            var next = $"{NewPassword}{i}";
            await SignedIn(await s.Client.PutAsJsonAsync(AuthRoutes.Password, new ChangePasswordRequest(current, next), Ct));
            current = next;
        }

        await LockedOut(await s.PostAsync(AuthRoutes.TwoFactorDisable, new ConfirmTwoFactorRequest(current, s.Code(key))));
    }

    [Fact]
    public async Task Setup_NotConfirmed_ChangesNothingAndExpires()
    {
        await using var s = await Setup.StartAsync();
        var key = await s.BeginAsync();

        Assert.False((await s.StatusAsync()).Enabled);
        await SignedIn(await s.LoginAsync());
        await WrongCode(await s.PostAsync(AuthRoutes.TwoFactorEnable, new EnableTwoFactorRequest(s.WrongCode(key))));
        Assert.False((await s.StatusAsync()).Enabled);

        s.Time.Advance(UserTwoFactor.SetupLifetime);
        await ApiAssert.Error(await s.PostAsync(AuthRoutes.TwoFactorEnable, new EnableTwoFactorRequest(s.Code(key))),
            HttpStatusCode.Conflict, AuthErrors.Codes.TwoFactorSetupExpired);
    }

    [Fact]
    public async Task Setup_NeedsThePassword_AndACodeWhenTwoFactorIsOn()
    {
        await using var s = await Setup.StartAsync();
        await ApiAssert.Error(await s.PostAsync(AuthRoutes.TwoFactorSetup, new ConfirmTwoFactorRequest(WrongPassword)),
            HttpStatusCode.BadRequest, AuthErrors.Codes.WrongPassword);
        await s.EnableAsync();

        await WrongCode(await s.PostAsync(AuthRoutes.TwoFactorSetup, new ConfirmTwoFactorRequest(Password)));
        await ApiAssert.Error(await s.Api.CreateClient().PostAsJsonAsync(AuthRoutes.TwoFactorSetup, new ConfirmTwoFactorRequest(Password), Ct),
            HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);
    }

    [Fact]
    public async Task SetupAgain_KeepsTheOldAppUntilTheNewOneIsConfirmed()
    {
        await using var s = await Setup.StartAsync();
        var (oldKey, oldCodes) = await s.EnableAsync();
        var newKey = await s.BeginAsync(s.Code(oldKey));
        s.Time.Advance(Step);

        await Invalid(await s.LoginAsync(s.Code(newKey)));
        await SignedIn(await s.LoginAsync(s.Code(oldKey)));

        await ApiAssert.Success<RecoveryCodesResponse>(
            await s.PostAsync(AuthRoutes.TwoFactorEnable, new EnableTwoFactorRequest(s.Code(newKey))));
        s.Time.Advance(Step);
        await Invalid(await s.LoginAsync(s.Code(oldKey)));
        await Invalid(await s.LoginAsync(recoveryCode: oldCodes[0]));
        await SignedIn(await s.LoginAsync(s.Code(newKey)));
    }

    [Fact]
    public async Task Enable_KeepsThisSession_EndsTheOthers()
    {
        await using var s = await Setup.StartAsync();
        var other = s.Api.CreateClient();
        await SignedIn(await s.LoginAsync(client: other));
        s.Api.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value.ValidationInterval = TimeSpan.Zero;

        await s.EnableAsync();

        await SignedIn(await s.Client.GetAsync(AuthRoutes.Me, Ct));
        await ApiAssert.Error(await other.GetAsync(AuthRoutes.Me, Ct), HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);
    }

    [Fact]
    public async Task Disable_NeedsACode_ThenThePasswordIsEnough()
    {
        await using var s = await Setup.StartAsync();
        await ApiAssert.Error(await s.PostAsync(AuthRoutes.TwoFactorDisable, new ConfirmTwoFactorRequest(Password)),
            HttpStatusCode.Conflict, AuthErrors.Codes.TwoFactorOff);
        var (key, _) = await s.EnableAsync();

        await WrongCode(await s.PostAsync(AuthRoutes.TwoFactorDisable, new ConfirmTwoFactorRequest(Password)));
        var response = await s.PostAsync(AuthRoutes.TwoFactorDisable, new ConfirmTwoFactorRequest(Password, s.Code(key)));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False((await s.StatusAsync()).Enabled);
        await SignedIn(await s.LoginAsync());
        Assert.Equal(0, await s.QueryAsync(db => db.Set<UserTwoFactor>().CountAsync(Ct)));
        Assert.Equal(0, await s.QueryAsync(db => db.Set<UserRecoveryCode>().CountAsync(Ct)));
        Assert.Equal(1, await s.AuditCountAsync(AuditActions.UserTwoFactorDisable));
    }

    [Fact]
    public async Task NewRecoveryCodes_ReplaceTheOldOnes()
    {
        await using var s = await Setup.StartAsync();
        await ApiAssert.Error(await s.PostAsync(AuthRoutes.TwoFactorRecoveryCodes, new ConfirmTwoFactorRequest(Password)),
            HttpStatusCode.Conflict, AuthErrors.Codes.TwoFactorOff);
        var (key, old) = await s.EnableAsync();

        var fresh = await ApiAssert.Success<RecoveryCodesResponse>(
            await s.PostAsync(AuthRoutes.TwoFactorRecoveryCodes, new ConfirmTwoFactorRequest(Password, s.Code(key))));

        await Invalid(await s.LoginAsync(recoveryCode: old[0]));
        await SignedIn(await s.LoginAsync(recoveryCode: fresh.RecoveryCodes[0]));
        Assert.Equal(1, await s.AuditCountAsync(AuditActions.UserRecoveryCodesCreate));
    }

    [Fact]
    public async Task Database_HoldsNoReadableKeyOrCode()
    {
        await using var s = await Setup.StartAsync();
        var (key, codes) = await s.EnableAsync();
        await s.BeginAsync(recoveryCode: codes[0]);

        var row = await s.QueryAsync(db => db.Set<UserTwoFactor>().AsNoTracking().SingleAsync(Ct));
        Assert.DoesNotContain(key, row.KeyCiphertext, StringComparison.Ordinal);
        Assert.StartsWith("dp1:", row.PendingKeyCiphertext, StringComparison.Ordinal);
        Assert.InRange(row.KeyCiphertext!.Length, 1, UserTwoFactor.KeyCiphertextMaxLength);
        var hashes = await s.QueryAsync(db => db.Set<UserRecoveryCode>().Select(c => c.CodeHash).ToListAsync(Ct));
        Assert.Equal(codes.Select(RecoveryCodes.Hash).Order(), hashes.Order());
    }

    /// <summary>The way back in without phone and recovery codes.</summary>
    [Fact]
    public async Task ResetPassword_OnTheHost_TurnsTwoFactorOff()
    {
        await using var s = await Setup.StartAsync();
        await s.EnableAsync();
        var console = new CommandConsole(new StringReader(NewPassword), new StringWriter(), new StringWriter(), _ => null, InputRedirected: true);

        Assert.Equal(ExitCodes.Ok, await ResetPasswordCommand.RunAsync(
            s.Api.Services, ["--email", TimeOpsApiFactory.AdminEmail, "--password-stdin"], console, Ct));

        await SignedIn(await s.LoginAsync(password: NewPassword));
        Assert.Equal(0, await s.QueryAsync(db => db.Set<UserRecoveryCode>().CountAsync(Ct)));
        Assert.Equal(1, await s.AuditCountAsync(AuditActions.UserTwoFactorDisable));
    }
}
