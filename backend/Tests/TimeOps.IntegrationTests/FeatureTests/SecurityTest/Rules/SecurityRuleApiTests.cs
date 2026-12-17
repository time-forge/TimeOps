using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Common;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Application.Services;
using TimeOps.Contracts.SecurityRules;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules.SecurityRuleRequests;
using SecurityRuleAction = TimeOps.Contracts.SecurityRules.SecurityRuleAction;
using SecurityRuleKind = TimeOps.Contracts.SecurityRules.SecurityRuleKind;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules;

/// <summary>System admins manage the rules. Each test has its own factory: rules are installation-wide.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SecurityRuleApiTests
{
    private const string Path = "/api/v1/builds";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<AuditEvent>> AuditAsync(TimeOpsApiFactory api)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.TargetType == SecurityRuleAudit.TargetType).OrderBy(e => e.Id).ToListAsync(Ct);
    }

    [Fact]
    public async Task NewInstall_HasTheSignInRule_OnceAfterEveryStart()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ISecurityRuleBootstrapService>().EnsureSystemRulesAsync(Ct);

        var list = await ListAsync(admin);

        Assert.True(list.RulesEnabled);
        var rule = Assert.Single(list.Items);
        Assert.True(rule is { IsSystem: true, Enabled: true, Action: SecurityRuleAction.Block, Kind: SecurityRuleKind.RateLimit });
        Assert.Equal(new SecurityRuleRateLimit(20, 60), rule.RateLimit);
        Assert.Equal([SecurityRuleField.Path, SecurityRuleField.Method], Assert.Single(rule.Conditions).Select(c => c.Field));
    }

    [Fact]
    public async Task Create_Update_Delete_AreStoredAndAudited()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();

        var created = await CreateAsync(admin, Limit(Path, "  Builds ", SecurityRuleAction.Log));
        Assert.Equal(("Builds", false, TimeOpsApiFactory.AdminEmail), (created.Name, created.IsSystem, created.CreatedBy));
        var second = await CreateAsync(admin, Limit("/api/v1/servers", "Another"));
        Assert.Equal([true, false, false], (await ListAsync(admin)).Items.Select(r => r.IsSystem));
        Assert.Equal([created.Id, second.Id], (await ListAsync(admin)).Items.Skip(1).Select(r => r.Id));

        var updated = await UpdateAsync(admin, created.Id,
            created.Edit() with { Action = SecurityRuleAction.Block, RateLimit = new SecurityRuleRateLimit(60, 120) });
        Assert.Equal((SecurityRuleAction.Block, new SecurityRuleRateLimit(60, 120)), (updated.Action, updated.RateLimit));
        Assert.NotEqual(created.ChangeToken, updated.ChangeToken);
        var same = await UpdateAsync(admin, created.Id, updated.Edit()); // nothing changed: no save, no audit
        Assert.Equal(updated.ChangeToken, same.ChangeToken);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, created.Id)).StatusCode);
        await ApiAssert.Error(await DeleteAsync(admin, created.Id), HttpStatusCode.NotFound, SecurityRuleErrors.Codes.NotFound);

        var audit = await AuditAsync(api);
        Assert.Equal([AuditActions.SecurityRuleCreate, AuditActions.SecurityRuleCreate, AuditActions.SecurityRuleUpdate, AuditActions.SecurityRuleDelete],
            audit.Select(e => e.Action));
        Assert.Equal("""{"fields":["action","rateLimit"]}""", audit[2].Details);
        Assert.Equal("Builds", audit[2].TargetName);
    }

    [Fact]
    public async Task Create_WithEveryPathOperator_ReturnsItAsSent()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();

        foreach (var op in Enum.GetValues<SecurityRuleOperator>())
        {
            var path = op == SecurityRuleOperator.Wildcard ? "/api/v1/workspaces/*/builds" : Path;
            var created = await CreateAsync(admin, Limit(Path, $"Rule {op}") with
            {
                Conditions = [[new SecurityRuleCondition(SecurityRuleField.Path, op, [path])]],
            });

            var stored = (await ListAsync(admin)).Items.Single(r => r.Id == created.Id);
            var condition = Assert.Single(Assert.Single(stored.Conditions));
            Assert.Equal((op, path), (condition.Operator, Assert.Single(condition.Values)));
        }
    }

    [Fact]
    public async Task Create_WithTakenNameInAnyCase_IsRefused()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var rule = await CreateAsync(admin, Limit(Path, "Builds"));
        var other = await CreateAsync(admin, Limit(Path, "Other"));

        await ApiAssert.Error(await PostAsync(admin, Limit(Path, " BUILDS ")), HttpStatusCode.Conflict, SecurityRuleErrors.Codes.NameTaken);
        await ApiAssert.Error(await PutAsync(admin, other.Id, other.Edit() with { Name = "builds" }), HttpStatusCode.Conflict,
            SecurityRuleErrors.Codes.NameTaken);
        Assert.Equal("BUILDS", (await UpdateAsync(admin, rule.Id, rule.Edit() with { Name = "BUILDS" })).Name); // its own name
    }

    [Fact]
    public async Task Create_Invalid_NamesTheFields()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var invalid = Limit("builds/*", "") with { RateLimit = new SecurityRuleRateLimit(1, 5) };

        var error = await ApiAssert.Error(await PostAsync(admin, invalid), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Equal(["conditions[0][0].values[0]", "name", "rateLimit.permitLimit", "rateLimit.windowSeconds"],
            error.Details!.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("""{"name":"x"}""")]
    [InlineData("""{"name":"x","kind":"rate_limit","action":"log","enabled":true,"conditions":[null],"rateLimit":{"permitLimit":5,"windowSeconds":60}}""")]
    [InlineData("""{"name":"x","kind":"rate_limit","action":"log","enabled":true,"conditions":[[null]],"rateLimit":{"permitLimit":5,"windowSeconds":60}}""")]
    [InlineData("""{"name":"x","kind":"rate_limit","action":"log","enabled":true,"conditions":[[{"field":"path","operator":"in","values":null}]],"rateLimit":null}""")]
    [InlineData("""{"name":"x","kind":9,"action":9,"enabled":true,"conditions":[[{"field":9,"operator":9,"values":["/"]}]],"rateLimit":{"permitLimit":5,"windowSeconds":60}}""")]
    [InlineData("""{"name":"x","kind":"rate_limit","action":"allow","enabled":true,"conditions":[],"rateLimit":null}""")]
    [InlineData("""{"name":"x\ud800","kind":"rate_limit","action":"log","enabled":true,"conditions":[[{"field":"path","operator":"in","values":["/"]}]],"rateLimit":{"permitLimit":5,"windowSeconds":60}}""")]
    public async Task Create_WithBrokenJson_IsABadRequest(string body)
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();

        var response = await admin.PostAsync(Route, new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithMoreConditionsThanTheColumnHolds_IsRefused()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var values = Enumerable.Range(0, 50).Select(i => "/" + i.ToString("D3") + new string('p', 190)).ToList();
        var request = Limit(Path) with
        {
            Conditions = [[new SecurityRuleCondition(SecurityRuleField.Path, SecurityRuleOperator.In, values)]],
        };

        var error = await ApiAssert.Error(await PostAsync(admin, request), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Equal("conditions", Assert.Single(error.Details!).Key);
    }

    [Fact]
    public async Task Create_OverFiftyRules_IsRefused()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            for (var i = 1; i <= SecurityRule.MaxUserRules; i++)
                db.Add(new SecurityRule($"Rule {i}", Domains.Entities.SecurityRuleKind.RateLimit, Domains.Entities.SecurityRuleAction.Log,
                    false, i, "[]", 5, 60, null, DateTime.UtcNow));
            await db.SaveChangesAsync(Ct);
        }

        await ApiAssert.Error(await PostAsync(admin, Limit(Path)), HttpStatusCode.Conflict, SecurityRuleErrors.Codes.LimitReached);
    }

    [Fact]
    public async Task Update_BasedOnAnOlderRead_IsRefused()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var read = await CreateAsync(admin, Limit(Path));
        await UpdateAsync(admin, read.Id, read.Edit() with { Enabled = false });

        await ApiAssert.Error(await PutAsync(admin, read.Id, read.Edit() with { Name = "Mine" }), HttpStatusCode.Conflict,
            CommonErrors.Codes.ConcurrencyConflict);
        await ApiAssert.Error(await PutAsync(admin, Guid.NewGuid(), read.Edit()), HttpStatusCode.NotFound, SecurityRuleErrors.Codes.NotFound);
    }

    [Fact]
    public async Task SystemRule_CannotBeDeletedNorGetOtherConditions()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var rule = await SignInRuleAsync(admin);

        await ApiAssert.Error(await DeleteAsync(admin, rule.Id), HttpStatusCode.Conflict, SecurityRuleErrors.Codes.IsSystem);
        await ApiAssert.Error(await PutAsync(admin, rule.Id, rule.Edit() with { Conditions = Limit(Path).Conditions }),
            HttpStatusCode.Conflict, SecurityRuleErrors.Codes.IsSystem);

        var changed = await UpdateAsync(admin, rule.Id, rule.Edit() with { Name = "Logins", RateLimit = new SecurityRuleRateLimit(50, 60) });
        Assert.Equal(("Logins", true, 50), (changed.Name, changed.IsSystem, changed.RateLimit!.PermitLimit));
        // Not only the service refuses: the repository does too.
        using var scope = api.Services.CreateScope();
        var rules = scope.ServiceProvider.GetRequiredService<ISecurityRuleRepository>();
        var row = await rules.FindAsync(rule.Id, Ct);
        Assert.Throws<InvalidOperationException>(() => rules.Delete(row!));
    }

    [Fact]
    public async Task Rules_AreForSystemAdminsOnly()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var rule = await CreateAsync(ws.Client, Limit(Path));
        foreach (var role in new[] { WorkspaceRoles.Admin, WorkspaceRoles.User })
        {
            var member = await TestMember.CreateAsync(api, ws, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync(Route, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(member.Client, Limit(Path, role))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(member.Client, rule.Id, rule.Edit())).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(member.Client, rule.Id)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(Route, Ct)).StatusCode);
    }
}
