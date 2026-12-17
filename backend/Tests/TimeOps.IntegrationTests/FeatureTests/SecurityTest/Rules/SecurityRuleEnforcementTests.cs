using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Commands;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Contracts.SecurityRules;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Security;
using TimeOps.Security.Rules;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules.SecurityRuleRequests;
using SecurityRuleAction = TimeOps.Contracts.SecurityRules.SecurityRuleAction;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules;

/// <summary>What a saved rule does to requests (docs/security.md SEC-45). The target is an anonymous endpoint.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SecurityRuleEnforcementTests
{
    private const string Target = AuthRoutes.Setup;
    private const string Visitor = "203.0.113.1";
    private const string OtherVisitor = "203.0.113.2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The status of one more request than the rule allows.</summary>
    private static async Task<HttpStatusCode> OverTheLimitAsync(SecurityRuleFactory api, string peer = Visitor, string path = Target)
    {
        for (var i = 0; i < MinLimit; i++) await api.GetAsync(path, peer);
        return (await api.GetAsync(path, peer)).StatusCode;
    }

    private static async Task<HttpStatusCode> SignInOverTheLimitAsync(SecurityRuleFactory api, int limit)
    {
        for (var i = 0; i < limit; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await api.SignInAsync(Visitor)).StatusCode);
        return (await api.SignInAsync(Visitor)).StatusCode;
    }

    [Fact]
    public async Task SavedRule_AppliesAtOnce_AndStopsWhenSwitchedOffOrDeleted()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.CreateSignedInClientAsync();
        Assert.Equal(HttpStatusCode.OK, await OverTheLimitAsync(api));

        var rule = await CreateAsync(admin, Limit(Target));
        Assert.Equal(HttpStatusCode.TooManyRequests, await OverTheLimitAsync(api));
        await ApiAssert.Error(await api.GetAsync(Target, Visitor), HttpStatusCode.TooManyRequests, SecurityRuleErrors.Codes.RateLimited);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(Target, OtherVisitor)).StatusCode);

        rule = await UpdateAsync(admin, rule.Id, rule.Edit() with { Enabled = false });
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(Target, Visitor)).StatusCode);
        rule = await UpdateAsync(admin, rule.Id, rule.Edit() with { Enabled = true });
        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.GetAsync(Target, Visitor)).StatusCode);
        await DeleteAsync(admin, rule.Id);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(Target, Visitor)).StatusCode);
    }

    [Fact]
    public async Task LogRule_RefusesNobody()
    {
        await using var api = new SecurityRuleFactory();
        await CreateAsync(await api.CreateSignedInClientAsync(), Limit(Target, action: SecurityRuleAction.Log));

        Assert.Equal(HttpStatusCode.OK, await OverTheLimitAsync(api));
    }

    [Fact]
    public async Task RuleOnEverything_NeverStopsTheHealthProbes()
    {
        await using var api = new SecurityRuleFactory();
        await CreateAsync(await api.CreateSignedInClientAsync(), Limit("/"));

        Assert.Equal(HttpStatusCode.TooManyRequests, await OverTheLimitAsync(api));
        Assert.Equal(HttpStatusCode.OK, await OverTheLimitAsync(api, path: ApiRoutes.Liveness));
        Assert.Equal(HttpStatusCode.OK, await OverTheLimitAsync(api, path: ApiRoutes.Readiness));
    }

    [Fact]
    public async Task SignInRule_ChangedNumbers_ApplyAtOnce()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.CreateSignedInClientAsync();
        var rule = await SignInRuleAsync(admin);
        rule = await UpdateAsync(admin, rule.Id, rule.Edit() with { RateLimit = new SecurityRuleRateLimit(MinLimit, 60) });
        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInOverTheLimitAsync(api, MinLimit));

        await UpdateAsync(admin, rule.Id, rule.Edit() with { Enabled = false });

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SignInAsync(Visitor)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignInRule_MissingOrUnreadable_AppliesAsInTheCatalog(bool missing)
    {
        await using var api = new SecurityRuleFactory();
        using (var scope = api.Services.CreateScope())
        {
            var row = scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<SecurityRule>().Where(r => r.SystemKey != null);
            if (missing) await row.ExecuteDeleteAsync(Ct);
            else await row.ExecuteUpdateAsync(s => s.SetProperty(r => r.PermitLimit, 0), Ct);
        }
        await api.Services.GetRequiredService<Snapshot<RuleSet>>().ReloadAsync(Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests,
            await SignInOverTheLimitAsync(api, SystemSecurityRules.SignIn.Definition.RateLimit!.PermitLimit));
    }

    [Fact]
    public async Task UnreadableRule_IsLeftOut_AndTheOthersApply()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.CreateSignedInClientAsync();
        var broken = await CreateAsync(admin, Limit("/api/v1/auth/me", "Broken"));
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<SecurityRule>().Where(r => r.Id == broken.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Conditions, "{not json"), Ct);

        await CreateAsync(admin, Limit(Target)); // reloads

        Assert.Equal(HttpStatusCode.TooManyRequests, await OverTheLimitAsync(api));
        Assert.Empty((await ListAsync(admin)).Items.Single(r => r.Id == broken.Id).Conditions); // listed, so it can be repaired
    }

    [Fact]
    public async Task RulesDisabledInTheConfiguration_OnlySystemRulesApply_WithTheCatalogsNumbers()
    {
        await using var api = new RulesOffFactory();
        var admin = await api.CreateSignedInClientAsync();
        await CreateAsync(admin, Limit(Target));
        var signIn = await SignInRuleAsync(admin);
        await UpdateAsync(admin, signIn.Id, signIn.Edit() with { Enabled = false });

        Assert.False((await ListAsync(admin)).RulesEnabled);
        Assert.Equal(HttpStatusCode.OK, await OverTheLimitAsync(api));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInOverTheLimitAsync(api, signIn.RateLimit!.PermitLimit));
    }

    [Fact]
    public async Task DisableCommand_SwitchesOffWhatPeopleCreated_AndKeepsTheSignInLimit()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.CreateSignedInClientAsync();
        await CreateAsync(admin, Limit("/api/v1/auth", "Too strict"));
        await CreateAsync(admin, Limit(Target, "Already off", enabled: false));
        Assert.Equal(HttpStatusCode.TooManyRequests, await OverTheLimitAsync(api));

        var (exit, output, error) = await RunAsync(api);

        Assert.Equal((ExitCodes.Ok, ""), (exit, error));
        Assert.Contains("Switched off: Too strict", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Already off", output, StringComparison.Ordinal);
        Assert.Equal([true, false, false], (await ListAsync(admin)).Items.Select(r => r.Enabled));
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(Target, Visitor)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            await SignInOverTheLimitAsync(api, SystemSecurityRules.SignIn.Definition.RateLimit!.PermitLimit));
        Assert.Contains("No security rule was on.", (await RunAsync(api)).Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisableCommand_WithWrongArguments_ShowsTheUsage()
    {
        await using var api = new SecurityRuleFactory();

        var (exit, _, error) = await RunAsync(api, "--all");
        var help = await RunAsync(api, "--help");

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.Contains("Usage:", error, StringComparison.Ordinal);
        Assert.Equal(ExitCodes.Ok, help.Exit);
        Assert.Contains("Usage:", help.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void HostCommands_AreFoundByName()
    {
        Assert.NotNull(HostCommands.Find(ResetPasswordCommand.Name));
        Assert.NotNull(HostCommands.Find(DisableSecurityRulesCommand.Name));
        Assert.Null(HostCommands.Find("--urls=http://localhost:5000"));
    }

    private static async Task<(int Exit, string Out, string Error)> RunAsync(TimeOpsApiFactory api, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var console = new CommandConsole(TextReader.Null, output, error, _ => null, InputRedirected: true);
        var exit = await HostCommands.Find(DisableSecurityRulesCommand.Name)!(api.Services, args, console, Ct);
        return (exit, output.ToString(), error.ToString());
    }

    private sealed class RulesOffFactory : SecurityRuleFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(SecurityOptions.RulesEnabledSetting, bool.FalseString);
        }
    }
}
