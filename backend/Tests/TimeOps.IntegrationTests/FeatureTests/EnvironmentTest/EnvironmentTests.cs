using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Environments;
using TimeOps.Contracts.Environments;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.EnvironmentTest.EnvironmentRequests;
using EnvironmentRuleMode = TimeOps.Contracts.Environments.EnvironmentRuleMode;

namespace TimeOps.IntegrationTests.FeatureTests.EnvironmentTest;

/// <summary>Environments of a workspace: CRUD, order, rules, the placement match, delete and audit.</summary>
public sealed class EnvironmentTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, Guid id, UpdateEnvironmentRequest request) =>
        ws.Client.PutAsJsonAsync(Url(ws, $"/{id}"), request, TestJson.Options, Ct);

    private static Task<HttpResponseMessage> ReorderAsync(TestWorkspace ws, params Guid[] ids) =>
        ws.Client.PutAsJsonAsync(Url(ws, "/order"), new ReorderEnvironmentsRequest(ids), TestJson.Options, Ct);

    [Fact]
    public async Task Create_ReturnsEnvironment_LastInOrder()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var dev = await CreateAsync(ws, Create("dev"));
        var prod = await CreateAsync(ws, Create("prod", isProtected: true));

        Assert.Equal(0, dev.SortOrder);
        Assert.Equal(1, prod.SortOrder);
        Assert.Equal("muted", dev.Color);
        Assert.True(prod.Protected);
        Assert.Equal(["dev", "prod"], (await ListAsync(ws)).Select(e => e.Name));
    }

    [Fact]
    public async Task Create_NameTakenIgnoringCaseAndSpaces_ReturnsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await CreateAsync(ws, Create("dev"));
        await ApiAssert.Error(await PostAsync(ws, Create(" Dev ")), HttpStatusCode.Conflict, EnvironmentErrors.Codes.NameTaken);
    }

    [Fact]
    public async Task Create_InvalidPattern_ReturnsValidationFailed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, Create("dev", false, new EnvironmentRuleRequest(null, "Bad Name", EnvironmentRuleMode.Default))),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_UnknownCluster_ReturnsClusterNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, Create("dev", false, new EnvironmentRuleRequest(Guid.NewGuid(), "*", EnvironmentRuleMode.Only))),
            HttpStatusCode.NotFound, ClusterErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Update_RulesNull_KeepsRules_AndRenames()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Create("dev", false, new EnvironmentRuleRequest(null, "dev-*", EnvironmentRuleMode.Default)));

        var updated = await ApiAssert.Success<EnvironmentResponse>(await PutAsync(ws, created.Id,
            new UpdateEnvironmentRequest("development", "the dev stage", "#7C3AED", false, null)));

        Assert.Equal("development", updated.Name);
        Assert.Equal("#7c3aed", updated.Color);
        Assert.Equal("dev-*", Assert.Single(updated.Rules).NamespacePattern);
    }

    [Fact]
    public async Task Reorder_SetsOrder()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var a = await CreateAsync(ws, Create("a"));
        var b = await CreateAsync(ws, Create("b"));
        var c = await CreateAsync(ws, Create("c"));

        var reordered = await ApiAssert.Success<IReadOnlyList<EnvironmentResponse>>(await ReorderAsync(ws, c.Id, a.Id, b.Id));

        Assert.Equal(["c", "a", "b"], reordered.Select(e => e.Name));
        Assert.Equal(["c", "a", "b"], (await ListAsync(ws)).Select(e => e.Name));
    }

    [Fact]
    public async Task Reorder_MissingOrDuplicateId_ReturnsOrderInvalid()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var a = await CreateAsync(ws, Create("a"));
        var b = await CreateAsync(ws, Create("b"));

        await ApiAssert.Error(await ReorderAsync(ws, a.Id), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.OrderInvalid);
        await ApiAssert.Error(await ReorderAsync(ws, a.Id, a.Id), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.OrderInvalid);
        await ApiAssert.Error(await ReorderAsync(ws, a.Id, b.Id, Guid.NewGuid()), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.OrderInvalid);
    }

    [Fact]
    public async Task Delete_WithApplications_UnlabelsThem()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws);
        var app = await AppTests.CreateAsync(ws, AppTests.Chart(cluster.Id));
        var dev = await CreateAsync(ws, Create("dev"));
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Set<App>().SingleAsync(a => a.Id == app.Id, Ct)).SetEnvironment(dev.Id);
            await db.SaveChangesAsync(Ct);
        }
        Assert.Equal(1, Assert.Single(await ListAsync(ws)).ApplicationCount);

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(Url(ws, $"/{dev.Id}"), Ct)).StatusCode);

        using var check = api.Services.CreateScope();
        var row = await check.ServiceProvider.GetRequiredService<AppDbContext>().Set<App>().AsNoTracking().SingleAsync(a => a.Id == app.Id, Ct);
        Assert.Null(row.EnvironmentId);
    }

    [Fact]
    public async Task Delete_NamedByScope_ReturnsInUse()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var prod = await CreateAsync(ws, Create("prod"));
        await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PostAsJsonAsync(ws.Url(VariableGroupEndpoints.Group),
            new CreateVariableGroupRequest("prod-secrets", null, [new VariableGroupScopeRequest(null, "*", prod.Id)]), TestJson.Options, Ct));

        var response = await ws.Client.DeleteAsync(Url(ws, $"/{prod.Id}"), Ct);

        await ApiAssert.Error(response, HttpStatusCode.Conflict, EnvironmentErrors.Codes.InUse);
    }

    [Fact]
    public async Task Match_PrefersExactPatternThenOrder()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws);
        var dev = await CreateAsync(ws, Create("dev", false, new EnvironmentRuleRequest(null, "*", EnvironmentRuleMode.Default)));
        var prod = await CreateAsync(ws, Create("prod", false, new EnvironmentRuleRequest(cluster.Id, "prd-apps", EnvironmentRuleMode.Default)));

        var exact = await ApiAssert.Success<EnvironmentMatchResponse>(await MatchAsync(ws, cluster.Id, "prd-apps"));
        var other = await ApiAssert.Success<EnvironmentMatchResponse>(await MatchAsync(ws, cluster.Id, "x"));

        Assert.Equal(prod.Id, exact.DefaultEnvironmentId);
        Assert.Equal(dev.Id, other.DefaultEnvironmentId);
        Assert.Empty(exact.AllowedEnvironmentIds);
    }

    [Fact]
    public async Task Match_OnlyRules_ReturnAllowedSet()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws);
        var prod = await CreateAsync(ws, Create("prod", true, new EnvironmentRuleRequest(cluster.Id, "*", EnvironmentRuleMode.Only)));
        var hotfix = await CreateAsync(ws, Create("hotfix", false, new EnvironmentRuleRequest(cluster.Id, "hotfix-*", EnvironmentRuleMode.Only)));

        var match = await ApiAssert.Success<EnvironmentMatchResponse>(await MatchAsync(ws, cluster.Id, "hotfix-1"));

        Assert.Equal(new HashSet<Guid> { prod.Id, hotfix.Id }, match.AllowedEnvironmentIds.ToHashSet());
    }

    [Fact]
    public async Task Get_OtherWorkspace_ReturnsNotFound()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(owner, Create("dev"));
        await ApiAssert.Error(await other.Client.GetAsync(Url(other, $"/{created.Id}"), Ct), HttpStatusCode.NotFound,
            EnvironmentErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Limit_51st_ReturnsLimit()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        for (var i = 0; i < AppEnvironment.MaxPerWorkspace; i++) await CreateAsync(ws, Create($"env-{i}"));
        await ApiAssert.Error(await PostAsync(ws, Create("one-more")), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.Limit);
    }

    [Fact]
    public async Task Audit_CreateUpdateDeleteReorder_Recorded()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var a = await CreateAsync(ws, Create("a"));
        var b = await CreateAsync(ws, Create("b"));
        await PutAsync(ws, a.Id, new UpdateEnvironmentRequest("a2", null, null, true, null));
        await ReorderAsync(ws, b.Id, a.Id);
        await ws.Client.DeleteAsync(Url(ws, $"/{b.Id}"), Ct);

        using var scope = api.Services.CreateScope();
        var actions = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.WorkspaceId == ws.Id && e.Category == AuditCategory.Environment).Select(e => e.Action).ToListAsync(Ct);
        Assert.Equal(2, actions.Count(x => x == AuditActions.EnvironmentCreate));
        Assert.Contains(AuditActions.EnvironmentUpdate, actions);
        Assert.Contains(AuditActions.EnvironmentReorder, actions);
        Assert.Contains(AuditActions.EnvironmentDelete, actions);
    }

    [Theory]
    [InlineData("purple")]
    [InlineData("#12345")]
    [InlineData("#gggggg")]
    public async Task Create_InvalidColor_ReturnsValidationFailed(string color)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await PostAsync(ws, new CreateEnvironmentRequest("dev", null, color, false, null)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }
}
