using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Commands;
using TimeOps.Api.Hubs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Contracts.SecurityRules;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Mcp;
using TimeOps.Security;
using TimeOps.Security.Rules;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules.SecurityRuleRequests;
using SecurityRuleAction = TimeOps.Contracts.SecurityRules.SecurityRuleAction;
using SecurityRuleKind = TimeOps.Contracts.SecurityRules.SecurityRuleKind;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules;

/// <summary>docs/security.md SEC-42: who may come in at all. Rules are installation-wide, so each test has its own factory.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class CustomRuleTests
{
    private const string Office = "203.0.113.7";
    private const string Stranger = "198.51.100.1";
    private const string Page = "/servers";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertBlockedAsync(HttpResponseMessage response) =>
        await ApiAssert.Error(response, HttpStatusCode.Forbidden, SecurityRuleErrors.Codes.Blocked);

    [Fact]
    public async Task Allowlist_ClosesEverythingToOthers_ExceptTheProbes()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);
        var rule = await CreateAsync(admin, Address(SecurityRuleOperator.NotIn, Office));
        Assert.Equal((SecurityRuleKind.Custom, null), (rule.Kind, rule.RateLimit));

        foreach (var path in new[] { AuthRoutes.Setup, AuthRoutes.Me, RunsHub.Route, McpSetup.Route, "/api/v1/nothing" })
            await AssertBlockedAsync(await api.GetAsync(path, Stranger));
        await AssertBlockedAsync(await api.SignInAsync(Stranger));
        var stolen = await api.AdminFromAsync(Stranger); // a valid session does not help
        await AssertBlockedAsync(await stolen.GetAsync(Route, Ct));
        var page = await api.GetAsync(Page, Stranger);
        Assert.Equal((HttpStatusCode.Forbidden, "text/plain"), (page.StatusCode, page.Content.Headers.ContentType?.MediaType));
        foreach (var probe in new[] { ApiRoutes.Liveness, ApiRoutes.Readiness })
            Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(probe, Stranger)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(AuthRoutes.Setup, Office)).StatusCode);
        await UpdateAsync(admin, rule.Id, rule.Edit() with { Enabled = false });
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(AuthRoutes.Setup, Stranger)).StatusCode);
    }

    [Fact]
    public async Task Allowlist_AForgedHeaderDoesNotHelp_ATrustedProxysDoes()
    {
        await using var api = new SecurityRuleFactory();
        await CreateAsync(await api.AdminFromAsync(Office), Address(SecurityRuleOperator.NotIn, Office));

        await AssertBlockedAsync(await api.SignInAsync(Stranger, forwardedFor: Office));
        await AssertBlockedAsync(await api.SignInAsync(SecurityRuleFactory.Proxy, forwardedFor: $"{Office}, {Stranger}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SignInAsync(SecurityRuleFactory.Proxy, forwardedFor: Office)).StatusCode);
    }

    [Fact]
    public async Task LogOnly_RefusesNobody()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);

        // Also for the author's own address: trying it out is the point.
        await CreateAsync(admin, Address(SecurityRuleOperator.In, Office, Stranger) with { Action = SecurityRuleAction.Log });

        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(AuthRoutes.Setup, Stranger)).StatusCode);
        Assert.Equal(Office, (await ListAsync(admin)).ClientIp);
    }

    [Fact]
    public async Task RuleAgainstTheAuthor_IsRefused_OnCreateChangeAndSwitchingOn()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);
        static async Task Refused(Task<HttpResponseMessage> response)
        {
            var error = await ApiAssert.Error(await response, HttpStatusCode.Conflict, SecurityRuleErrors.Codes.BlocksYou);
            Assert.Contains(Office, error.Message, StringComparison.Ordinal);
        }

        await Refused(PostAsync(admin, Address(SecurityRuleOperator.NotIn, Stranger)));
        var off = await CreateAsync(admin, Address(SecurityRuleOperator.NotIn, Stranger) with { Enabled = false });
        await Refused(PutAsync(admin, off.Id, off.Edit() with { Enabled = true }));
        var log = await UpdateAsync(admin, off.Id, off.Edit() with { Enabled = true, Action = SecurityRuleAction.Log });
        await Refused(PutAsync(admin, off.Id, log.Edit() with { Action = SecurityRuleAction.Block }));
        var other = await CreateAsync(admin, Address(SecurityRuleOperator.In, Stranger) with { Name = "Blocklist" });
        await Refused(PutAsync(admin, other.Id, other.Edit() with { Conditions = Address(SecurityRuleOperator.In, Office).Conditions }));

        Assert.Equal(SecurityRuleAction.Log, (await ListAsync(admin)).Items.Single(r => r.Id == off.Id).Action); // nothing was saved
        await AssertBlockedAsync(await api.GetAsync(AuthRoutes.Setup, Stranger)); // the blocklist is as it was
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/settings")]
    [InlineData("/assets")]
    [InlineData(OwnAccess.SetupPath)]
    [InlineData(OwnAccess.MePath)]
    [InlineData(OwnAccess.WorkspacesPath)]
    [InlineData(OwnAccess.RulesPath)]
    [InlineData(SystemSecurityRules.SignInPath)]
    public async Task RuleOnAPathTheAuthorNeeds_IsRefused(string path)
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);
        var request = Address(SecurityRuleOperator.In, Office) with
        {
            Conditions = [[new SecurityRuleCondition(SecurityRuleField.Path, SecurityRuleOperator.StartsWith, [path])]],
        };

        await ApiAssert.Error(await PostAsync(admin, request), HttpStatusCode.Conflict, SecurityRuleErrors.Codes.BlocksYou);
    }

    [Fact]
    public async Task RuleOnAPathTheAuthorDoesNotNeed_IsSaved_AndApplies()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);
        await CreateAsync(admin, Address(SecurityRuleOperator.In, Office) with
        {
            Conditions = [[new SecurityRuleCondition(SecurityRuleField.Path, SecurityRuleOperator.StartsWith, [McpSetup.Route])]],
        });

        await AssertBlockedAsync(await api.GetAsync(McpSetup.Route, Office));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(Route, Ct)).StatusCode);
    }

    [Fact]
    public void OwnAccess_NamesTheApisRoutes()
    {
        Assert.Equal(Route, OwnAccess.RulesPath);
        Assert.Equal(AuthRoutes.Setup, OwnAccess.SetupPath);
        Assert.Equal(AuthRoutes.Me, OwnAccess.MePath);
        Assert.Equal(TestWorkspace.Route, OwnAccess.WorkspacesPath);
    }

    [Fact]
    public async Task DisableCommand_LetsEveryoneInAgain()
    {
        await using var api = new SecurityRuleFactory();
        await CreateAsync(await api.AdminFromAsync(Office), Address(SecurityRuleOperator.NotIn, Office));
        await AssertBlockedAsync(await api.GetAsync(AuthRoutes.Setup, Stranger));

        var console = new CommandConsole(TextReader.Null, TextWriter.Null, TextWriter.Null, _ => null, InputRedirected: true);
        Assert.Equal(ExitCodes.Ok, await HostCommands.Find(DisableSecurityRulesCommand.Name)!(api.Services, [], console, Ct));

        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(AuthRoutes.Setup, Stranger)).StatusCode);
    }

    [Fact]
    public async Task RulesDisabledInTheConfiguration_LetsEveryoneIn()
    {
        await using var api = new RulesOffFactory();
        await CreateAsync(await api.AdminFromAsync(Office), Address(SecurityRuleOperator.NotIn, Office));

        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(AuthRoutes.Setup, Stranger)).StatusCode);
    }

    [Fact]
    public async Task ClientIp_InARateLimit_IsRefusedOnSave_ButAStoredOneStillApplies()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);
        var withIp = Limit(AuthRoutes.Setup) with { Conditions = Address(SecurityRuleOperator.NotIn, Office).Conditions };

        var error = await ApiAssert.Error(await PostAsync(admin, withIp), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Equal("conditions[0][0].field", Assert.Single(error.Details!).Key);
        var rule = await CreateAsync(admin, Limit(AuthRoutes.Setup));
        await ApiAssert.Error(await PutAsync(admin, rule.Id, rule.Edit() with { Conditions = withIp.Conditions }),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<SecurityRule>().Where(r => r.Id == rule.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Conditions,
                    """[[{"field":"client_ip","operator":"not_in","values":["203.0.113.7"]}]]"""), Ct);
        await api.Services.GetRequiredService<Snapshot<RuleSet>>().ReloadAsync(Ct);
        for (var i = 0; i < MinLimit; i++) await api.GetAsync(AuthRoutes.Setup, Stranger);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.GetAsync(AuthRoutes.Setup, Stranger)).StatusCode);
    }

    [Fact]
    public async Task KindOfARule_NeverChanges()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);
        var custom = await CreateAsync(admin, Address(SecurityRuleOperator.In, Stranger));
        var limit = await CreateAsync(admin, Limit("/api/v1/builds"));
        var path = limit.Conditions;

        await ApiAssert.Error(await PutAsync(admin, custom.Id, custom.Edit() with { Conditions = path, RateLimit = new SecurityRuleRateLimit(5, 60) }),
            HttpStatusCode.Conflict, SecurityRuleErrors.Codes.KindFixed);
        await ApiAssert.Error(await PutAsync(admin, limit.Id, limit.Edit() with { RateLimit = null }),
            HttpStatusCode.Conflict, SecurityRuleErrors.Codes.KindFixed);
        await ApiAssert.Error(await PostAsync(admin, Address(SecurityRuleOperator.In, Stranger) with { Name = "x", RateLimit = new SecurityRuleRateLimit(5, 60) }),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task EachKind_HasItsOwnFifty()
    {
        await using var api = new SecurityRuleFactory();
        var admin = await api.AdminFromAsync(Office);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            for (var i = 1; i <= SecurityRule.MaxUserRules; i++)
                db.Add(new SecurityRule($"Rule {i}", Domains.Entities.SecurityRuleKind.Custom, Domains.Entities.SecurityRuleAction.Log,
                    false, i, "[]", null, null, null, DateTime.UtcNow));
            await db.SaveChangesAsync(Ct);
        }

        await ApiAssert.Error(await PostAsync(admin, Address(SecurityRuleOperator.In, Stranger)), HttpStatusCode.Conflict,
            SecurityRuleErrors.Codes.LimitReached);
        await CreateAsync(admin, Limit("/api/v1/builds"));
    }

    [Fact]
    public async Task CustomRules_AreForSystemAdminsOnly()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var rule = await CreateAsync(ws.Client, Address(SecurityRuleOperator.In, Stranger));
        foreach (var role in new[] { WorkspaceRoles.Admin, WorkspaceRoles.User })
        {
            var member = (await TestMember.CreateAsync(api, ws, role)).Client;
            Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(Route, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await PostAsync(member, Address(SecurityRuleOperator.In, Stranger) with { Name = role })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(member, rule.Id, rule.Edit() with { Enabled = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(member, rule.Id)).StatusCode);
        }
        Assert.True((await ListAsync(ws.Client)).Items.Single(r => r.Id == rule.Id).Enabled);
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
