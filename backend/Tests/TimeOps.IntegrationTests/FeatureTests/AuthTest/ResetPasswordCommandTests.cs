using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Commands;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

/// <summary>
/// <c>TimeOps.Api reset-password</c> run against a hosted Api's services (same configuration and database). Each test
/// has its own factory: the admin's password changes.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ResetPasswordCommandTests
{
    private const string NewPassword = "N3w-Passw0rd!";
    private const string WrongPassword = "Wrong-Passw0rd!";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<TimeOpsApiFactory> StartAsync()
    {
        var api = new TimeOpsApiFactory();
        await api.CreateSignedInClientAsync();
        return api;
    }

    private static Task<HttpResponseMessage> LoginAsync(TimeOpsApiFactory api, string password) =>
        api.CreateClient().PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(TimeOpsApiFactory.AdminEmail, password, false), Ct);

    /// <summary>A console with <paramref name="stdin"/> as redirected input, or a terminal answering <paramref name="typed"/>.</summary>
    private sealed class FakeConsole(string stdin = "", bool redirected = false, params string[] typed)
    {
        private readonly Queue<string> _typed = new(typed);
        public StringWriter Out { get; } = new();
        public StringWriter Error { get; } = new();
        public List<string> Prompts { get; } = [];

        public CommandConsole Console => new(new StringReader(stdin), Out, Error, prompt =>
        {
            Prompts.Add(prompt);
            return _typed.Dequeue();
        }, redirected);
    }

    private static Task<int> RunAsync(TimeOpsApiFactory api, FakeConsole console, params string[] args) =>
        ResetPasswordCommand.RunAsync(api.Services, args, console.Console, Ct);

    [Fact]
    public async Task Reset_PasswordStdin_SignsInWithNewPassword_UnlocksChangesStampAndAudits()
    {
        await using var api = await StartAsync();
        for (var i = 0; i < IdentitySetupLimits.MaxFailedAccessAttempts; i++) await LoginAsync(api, WrongPassword);
        await ApiAssert.Error(await LoginAsync(api, TimeOpsApiFactory.AdminPassword), HttpStatusCode.Forbidden, AuthErrors.Codes.LockedOut);
        var stampBefore = await StampAsync(api);
        var console = new FakeConsole(NewPassword + "\n", redirected: true);

        var exit = await RunAsync(api, console, "--email", $" {TimeOpsApiFactory.AdminEmail.ToUpperInvariant()} ", "--password-stdin");

        Assert.Equal(ExitCodes.Ok, exit);
        Assert.Contains("Password reset for", console.Out.ToString(), StringComparison.Ordinal);
        Assert.Equal("", console.Error.ToString());
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api, NewPassword));
        await ApiAssert.Error(await LoginAsync(api, TimeOpsApiFactory.AdminPassword), HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);
        Assert.NotEqual(stampBefore, await StampAsync(api));

        using var scope = api.Services.CreateScope();
        var audit = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .SingleAsync(e => e.Action == AuditActions.UserPasswordReset, Ct);
        Assert.Equal((AuditCategory.Auth, AuthAudit.TargetType, TimeOpsApiFactory.AdminEmail, (Guid?)null),
            (audit.Category, audit.TargetType, audit.TargetName, audit.WorkspaceId));
        Assert.DoesNotContain(NewPassword, audit.Details ?? "", StringComparison.Ordinal);
    }

    /// <summary>The way back in when the system admins locked each other.</summary>
    [Fact]
    public async Task Reset_UnlocksAUserLockedByASystemAdmin()
    {
        await using var api = await StartAsync();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var admin = await db.Users.AsNoTracking().SingleAsync(Ct);
            Assert.True(await scope.ServiceProvider.GetRequiredService<IUserRepository>().TryLockAsync(admin.Id, DateTime.UtcNow, Ct));
        }
        await ApiAssert.Error(await LoginAsync(api, TimeOpsApiFactory.AdminPassword), HttpStatusCode.Forbidden, AuthErrors.Codes.AccountLocked);

        var console = new FakeConsole(NewPassword + "\n", redirected: true);
        Assert.Equal(ExitCodes.Ok, await RunAsync(api, console, "--email", TimeOpsApiFactory.AdminEmail, "--password-stdin"));

        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api, NewPassword));
    }

    [Fact]
    public async Task Reset_Interactive_AsksTwice_MismatchChangesNothing()
    {
        await using var api = await StartAsync();

        var mismatch = new FakeConsole(typed: [NewPassword, "Other-Passw0rd!"]);
        Assert.Equal(ExitCodes.Failed, await RunAsync(api, mismatch, "--email", TimeOpsApiFactory.AdminEmail));
        Assert.Contains("do not match", mismatch.Error.ToString(), StringComparison.Ordinal);
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api, TimeOpsApiFactory.AdminPassword));

        var typed = new FakeConsole(typed: [NewPassword, NewPassword]);
        Assert.Equal(ExitCodes.Ok, await RunAsync(api, typed, $"--email={TimeOpsApiFactory.AdminEmail}"));
        Assert.Equal(2, typed.Prompts.Count);
        Assert.DoesNotContain(NewPassword, typed.Out.ToString(), StringComparison.Ordinal);
        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api, NewPassword));
    }

    [Fact]
    public async Task Reset_PasswordFile_TrimsTheFinalNewlineOnly()
    {
        await using var api = await StartAsync();
        var file = Path.Combine(Path.GetTempPath(), "timeops-reset-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(file, " " + NewPassword + "\r\n", Ct);
        try
        {
            Assert.Equal(ExitCodes.Ok, await RunAsync(api, new FakeConsole(), "--email", TimeOpsApiFactory.AdminEmail, "--password-file", file));
        }
        finally
        {
            File.Delete(file);
        }

        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api, " " + NewPassword));
    }

    [Fact]
    public async Task Reset_UnknownEmail_WeakPassword_NoTerminal_Fail_AndChangeNothing()
    {
        await using var api = await StartAsync();

        var unknown = new FakeConsole(NewPassword, redirected: true);
        Assert.Equal(ExitCodes.Failed, await RunAsync(api, unknown, "--email", "nobody@timeops.test", "--password-stdin"));
        Assert.Contains("nobody@timeops.test", unknown.Error.ToString(), StringComparison.Ordinal);

        var weak = new FakeConsole("weakpassword", redirected: true);
        Assert.Equal(ExitCodes.Failed, await RunAsync(api, weak, "--email", TimeOpsApiFactory.AdminEmail, "--password-stdin"));
        Assert.Contains("  password:", weak.Error.ToString(), StringComparison.Ordinal);

        var noTerminal = new FakeConsole(redirected: true);
        Assert.Equal(ExitCodes.Failed, await RunAsync(api, noTerminal, "--email", TimeOpsApiFactory.AdminEmail));
        Assert.Contains("--password-stdin", noTerminal.Error.ToString(), StringComparison.Ordinal);

        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(api, TimeOpsApiFactory.AdminPassword));
    }

    [Theory]
    [InlineData]
    [InlineData("--email")]
    [InlineData("--unknown")]
    [InlineData("--email", "a@b.c", "--password-stdin", "--password-file", "x")]
    public async Task Reset_BadArguments_PrintUsage_ExitTwo(params string[] args)
    {
        await using var api = new TimeOpsApiFactory();
        var console = new FakeConsole();

        Assert.Equal(ExitCodes.Usage, await RunAsync(api, console, args));
        Assert.NotEqual("", console.Error.ToString());
    }

    [Fact]
    public async Task Help_PrintsUsage_ExitZero()
    {
        await using var api = new TimeOpsApiFactory();
        var console = new FakeConsole();

        Assert.Equal(ExitCodes.Ok, await RunAsync(api, console, "--help"));
        Assert.Contains("--password-stdin", console.Out.ToString(), StringComparison.Ordinal);
    }

    private static async Task<string?> StampAsync(TimeOpsApiFactory api)
    {
        using var scope = api.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        return (await users.FindByEmailAsync(TimeOpsApiFactory.AdminEmail))?.SecurityStamp;
    }

    /// <summary>Identity's lockout threshold (Infra <c>IdentitySetup.MaxFailedAccessAttempts</c>).</summary>
    private static class IdentitySetupLimits
    {
        public const int MaxFailedAccessAttempts = TimeOps.Infra.Extensions.IdentitySetup.MaxFailedAccessAttempts;
    }
}
