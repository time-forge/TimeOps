using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.VariableGroups;
using TimeOps.Application.Features.Secrets;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;
using AppRunMode = TimeOps.Contracts.Apps.AppRunMode;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;

/// <summary>Variable groups: names unique per group, ordered attachment (last wins), scopes, and the in-use rules.</summary>
public sealed class VariableGroupTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Key = "DB_PASSWORD";
    private const string Values = "auth:\n  password: ${{ secrets.DB_PASSWORD }}";

    private static string Groups(TestWorkspace ws, string suffix = "") => ws.Url(VariableGroupEndpoints.Group + suffix);

    private static Task<HttpResponseMessage> PostGroupAsync(TestWorkspace ws, string name, params VariableGroupScopeRequest[] scopes) =>
        ws.Client.PostAsJsonAsync(Groups(ws), new CreateVariableGroupRequest(name, null, scopes), TestJson.Options, Ct);

    private static async Task<VariableGroupResponse> GroupAsync(TestWorkspace ws, string name, params VariableGroupScopeRequest[] scopes) =>
        await ApiAssert.Success<VariableGroupResponse>(await PostGroupAsync(ws, name, scopes));

    private static async Task<WorkspaceSecretResponse> SecretAsync(TestWorkspace ws, Guid? groupId, string value, string name = Key) =>
        await ApiAssert.Success<WorkspaceSecretResponse>(await ws.Client.PostAsJsonAsync(SecretRequests.Url(ws),
            new CreateSecretRequest(name, value, null, groupId), TestJson.Options, Ct));

    private static CreateAppRequest Chart(Guid clusterId, string ns, IReadOnlyList<Guid>? groups, string values = Values, string name = "web") =>
        new(clusterId, name, ns, AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", values, null, false, false, null, null, null, groups);

    private static UpdateAppRequest Update(IReadOnlyList<Guid>? groups, string values = Values) =>
        new(AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", values, null, false, false, null, null, null, groups);

    private static Task<HttpResponseMessage> PutAppAsync(TestWorkspace ws, Guid appId, UpdateAppRequest request) =>
        ws.Client.PutAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{appId}"), request, TestJson.Options, Ct);

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<(TestWorkspace Ws, Guid ClusterId)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        return (ws, (await ClusterRequests.CreateAsync(ws)).Id);
    }

    /// <summary>The values the renderer received for a namespace (secrets substituted).</summary>
    private string? RenderedValues(string ns) => api.Renderer.Requests.LastOrDefault(r => r.Namespace == ns)?.ValuesYaml;

    [Fact]
    public async Task NewWorkspace_HasDefaultGroup_WithWorkspaceId()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var groups = await ApiAssert.Success<List<VariableGroupResponse>>(await ws.Client.GetAsync(Groups(ws), Ct));

        var group = Assert.Single(groups);
        Assert.Equal((ws.Id, VariableGroup.DefaultName, true, VariableGroupProvider.Timeops), (group.Id, group.Name, group.IsDefault, group.Provider));
        Assert.Empty(group.Scopes);
    }

    [Fact]
    public async Task Create_Validation_NameTaken_UnknownCluster()
    {
        var (ws, clusterId) = await SeedAsync();
        await GroupAsync(ws, "n8n-prd", new VariableGroupScopeRequest(clusterId, "*-prd"));

        await ApiAssert.Error(await PostGroupAsync(ws, "N8N Prd"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostGroupAsync(ws, "ok", new VariableGroupScopeRequest(null, "Bad_Ns")), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostGroupAsync(ws, "n8n-prd"), HttpStatusCode.Conflict, VariableGroupErrors.Codes.NameTaken);
        await ApiAssert.Error(await PostGroupAsync(ws, "other", new VariableGroupScopeRequest(Guid.NewGuid(), "*")), HttpStatusCode.BadRequest,
            VariableGroupErrors.Codes.ClusterUnknown);
    }

    [Fact]
    public async Task SameName_InTwoGroups_Allowed_TwiceInOneGroup_Conflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var prd = await GroupAsync(ws, "prd");

        var inDefault = await SecretAsync(ws, null, "dev-value");
        var inPrd = await SecretAsync(ws, prd.Id, "prd-value");

        Assert.Equal((ws.Id, VariableGroup.DefaultName), (inDefault.GroupId, inDefault.GroupName));
        Assert.Equal((prd.Id, "prd"), (inPrd.GroupId, inPrd.GroupName));
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(SecretRequests.Url(ws), new CreateSecretRequest(Key, "x", null, prd.Id), TestJson.Options, Ct),
            HttpStatusCode.Conflict, SecretErrors.Codes.NameTaken);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(SecretRequests.Url(ws), new CreateSecretRequest("X", "x", null, Guid.NewGuid()), TestJson.Options, Ct),
            HttpStatusCode.NotFound, VariableGroupErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Run_LastAttachedGroupWins_AndRunRecordsTheGroup()
    {
        var (ws, clusterId) = await SeedAsync();
        var shared = await GroupAsync(ws, "shared");
        var prd = await GroupAsync(ws, "prd");
        await SecretAsync(ws, shared.Id, "shared-value");
        await SecretAsync(ws, prd.Id, "prd-value");
        var ns = Ns();
        var app = await AppTests.CreateAsync(ws, Chart(clusterId, ns, [shared.Id, prd.Id]));

        var done = await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains("prd-value", RenderedValues(ns), StringComparison.Ordinal);
        Assert.DoesNotContain("shared-value", RenderedValues(ns), StringComparison.Ordinal);
        Assert.Equal("prd", done.VariableGroups[Key]);
        Assert.Equal(["shared", "prd"], app.VariableGroups.Select(g => g.Name));
    }

    [Fact]
    public async Task Save_NameOnlyInAnotherGroup_IsUnknown_UnknownGroup_IsRejected()
    {
        var (ws, clusterId) = await SeedAsync();
        var prd = await GroupAsync(ws, "prd");
        await SecretAsync(ws, prd.Id, "prd-value");

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, Ns(), null)), HttpStatusCode.BadRequest,
            AppErrors.Codes.SecretUnknown);
        Assert.Contains(Key, error.Message, StringComparison.Ordinal);
        await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, Ns(), [Guid.NewGuid()])), HttpStatusCode.BadRequest,
            AppErrors.Codes.VariableGroupUnknown);
        await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, Ns(), [prd.Id, prd.Id])), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Scope_DeniesOtherTargets_OnSave_AndNarrowingThatStrandsAnApp_IsRefused()
    {
        var (ws, clusterId) = await SeedAsync();
        var other = await ClusterRequests.CreateAsync(ws, "other");
        var prd = await GroupAsync(ws, "prd", new VariableGroupScopeRequest(clusterId, "*-prd"));
        await SecretAsync(ws, prd.Id, "prd-value");

        await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, "shop-dev", [prd.Id])), HttpStatusCode.BadRequest,
            AppErrors.Codes.VariableGroupNotAllowed);
        await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(other.Id, "shop-prd", [prd.Id])), HttpStatusCode.BadRequest,
            AppErrors.Codes.VariableGroupNotAllowed);
        var app = await AppTests.CreateAsync(ws, Chart(clusterId, "shop-prd", [prd.Id]));

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(Groups(ws, $"/{prd.Id}"),
                new UpdateVariableGroupRequest(null, [new VariableGroupScopeRequest(clusterId, "*-live")]), TestJson.Options, Ct),
            HttpStatusCode.Conflict, VariableGroupErrors.Codes.ScopeExcludesApps);
        var widened = await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PutAsJsonAsync(Groups(ws, $"/{prd.Id}"),
            new UpdateVariableGroupRequest("prod values", [new VariableGroupScopeRequest(clusterId, "*-prd"), new VariableGroupScopeRequest(null, "*-live")]),
            TestJson.Options, Ct));
        Assert.Equal(2, widened.Scopes.Count);
        Assert.Equal(app.Name, Assert.Single(widened.UsedBy).AppName);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_ScopeChangedAfterSave_FailsBeforeConnecting()
    {
        var (ws, clusterId) = await SeedAsync();
        var prd = await GroupAsync(ws, "prd");
        await SecretAsync(ws, prd.Id, "prd-value");
        var app = await AppTests.CreateAsync(ws, Chart(clusterId, "shop-dev", [prd.Id]));
        using (var scope = api.Services.CreateScope())
        {
            // Bypasses the service check on purpose: scopes can also change between a save and a run.
            var groups = scope.ServiceProvider.GetRequiredService<IVariableGroupRepository>();
            var group = (await groups.FindAsync(ws.Id, prd.Id, Ct))!;
            group.Update(null, [(clusterId, "*-prd", null)], "tester", DateTime.UtcNow);
            await groups.SaveChangesAsync(Ct);
        }
        var sessionsBefore = api.Sessions.Count;

        var done = await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("prd", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("scopes", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(sessionsBefore, api.Sessions.Count);
    }

    [Fact]
    public async Task Reorder_SameVersions_MarksSecretsChanged()
    {
        var (ws, clusterId) = await SeedAsync();
        var a = await GroupAsync(ws, "a");
        var b = await GroupAsync(ws, "b");
        await SecretAsync(ws, a.Id, "a-value");
        await SecretAsync(ws, b.Id, "b-value");
        var app = await AppTests.CreateAsync(ws, Chart(clusterId, Ns(), [a.Id, b.Id]));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        Assert.False((await ApiAssert.Success<AppResponse>(await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{app.Id}"), Ct))).SecretsChanged);

        var reordered = await ApiAssert.Success<AppResponse>(await PutAppAsync(ws, app.Id, Update([b.Id, a.Id])));

        Assert.True(reordered.SecretsChanged);
        Assert.Equal(["b", "a"], reordered.VariableGroups.Select(g => g.Name));
    }

    [Fact]
    public async Task InUse_IsTheResolvedSecret_NotEveryNamesake()
    {
        var (ws, clusterId) = await SeedAsync();
        var a = await GroupAsync(ws, "a");
        var b = await GroupAsync(ws, "b");
        var shadowed = await SecretAsync(ws, a.Id, "a-value");
        var winner = await SecretAsync(ws, b.Id, "b-value");
        var app = await AppTests.CreateAsync(ws, Chart(clusterId, Ns(), [a.Id, b.Id]));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);

        var list = await ApiAssert.Success<List<WorkspaceSecretResponse>>(await ws.Client.GetAsync(SecretRequests.Url(ws), Ct));
        Assert.Empty(list.Single(s => s.Id == shadowed.Id).UsedBy);
        Assert.Equal(1, Assert.Single(list.Single(s => s.Id == winner.Id).UsedBy).AppliedVersion);

        var skipped = await ApiAssert.Success<List<SecretApplyResultResponse>>(await ws.Client.PostAsJsonAsync(
            SecretRequests.Url(ws, $"/{shadowed.Id}/apply"), new ApplySecretRequest([app.Id]), TestJson.Options, Ct));
        Assert.Equal(ApplyItemStatus.Skipped, Assert.Single(skipped).Status);

        await ApiAssert.Error(await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{winner.Id}"), Ct), HttpStatusCode.Conflict, SecretErrors.Codes.InUse);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{shadowed.Id}"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_Default_NotEmpty_InUse_ThenOk_AndAudited()
    {
        var (ws, clusterId) = await SeedAsync();
        var full = await GroupAsync(ws, "full");
        await SecretAsync(ws, full.Id, "v");
        var attached = await GroupAsync(ws, "attached");
        await AppTests.CreateAsync(ws, Chart(clusterId, Ns(), [attached.Id], values: "replicas: 1"));
        var empty = await GroupAsync(ws, "empty");

        await ApiAssert.Error(await ws.Client.DeleteAsync(Groups(ws, $"/{ws.Id}"), Ct), HttpStatusCode.Conflict, VariableGroupErrors.Codes.Default);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Groups(ws, $"/{full.Id}"), Ct), HttpStatusCode.Conflict, VariableGroupErrors.Codes.NotEmpty);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Groups(ws, $"/{attached.Id}"), Ct), HttpStatusCode.Conflict, VariableGroupErrors.Codes.InUse);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(Groups(ws, $"/{empty.Id}"), Ct)).StatusCode);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        var actions = await db.Set<AuditEvent>().AsNoTracking().Where(e => e.WorkspaceId == ws.Id && e.TargetKey == empty.Id.ToString())
            .Select(e => e.Action).ToListAsync(Ct);
        Assert.Equal([AuditActions.VariableGroupCreate, AuditActions.VariableGroupDelete], actions.Order());
    }

    [Fact]
    public async Task ClusterNamedByAScope_CannotBeDeleted()
    {
        var (ws, clusterId) = await SeedAsync();
        await GroupAsync(ws, "prd", new VariableGroupScopeRequest(clusterId, "*"));

        var error = await ApiAssert.Error(await ws.Client.DeleteAsync(ClusterRequests.ById(ws, clusterId), Ct), HttpStatusCode.Conflict,
            ClusterErrors.Codes.UsedByVariableGroup);

        Assert.Contains("prd", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_Delete_UnknownGroup_NotFound_UnknownCluster_BadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var group = await GroupAsync(ws, "prd");
        var missing = Guid.NewGuid();

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(Groups(ws, $"/{missing}"), new UpdateVariableGroupRequest(null, null), TestJson.Options, Ct),
            HttpStatusCode.NotFound, VariableGroupErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Groups(ws, $"/{missing}"), Ct), HttpStatusCode.NotFound, VariableGroupErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(Groups(ws, $"/{group.Id}"),
                new UpdateVariableGroupRequest(null, [new VariableGroupScopeRequest(Guid.NewGuid(), "*")]), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, VariableGroupErrors.Codes.ClusterUnknown);
    }

    [Fact]
    public async Task Update_NullScopes_KeepsThem_EmptyClearsThem_AndIsAudited()
    {
        var (ws, clusterId) = await SeedAsync();
        var group = await GroupAsync(ws, "prd", new VariableGroupScopeRequest(clusterId, "*-prd"));

        var kept = await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PutAsJsonAsync(Groups(ws, $"/{group.Id}"),
            new UpdateVariableGroupRequest("prod", null), TestJson.Options, Ct));
        var cleared = await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PutAsJsonAsync(Groups(ws, $"/{group.Id}"),
            new UpdateVariableGroupRequest("prod", []), TestJson.Options, Ct));

        Assert.Equal(("prod", "*-prd"), (kept.Description, Assert.Single(kept.Scopes).NamespacePattern));
        Assert.Empty(cleared.Scopes);
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        Assert.Equal(2, await db.Set<AuditEvent>().AsNoTracking()
            .CountAsync(e => e.WorkspaceId == ws.Id && e.TargetKey == group.Id.ToString() && e.Action == AuditActions.VariableGroupUpdate, Ct));
    }

    [Fact]
    public async Task Save_EmptyGroupList_IsValidationError()
    {
        var (ws, clusterId) = await SeedAsync();

        await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, Ns(), [], values: "replicas: 1")), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task SaveAndApply_FollowsTheLastApplysGroups_NotUnappliedEdits()
    {
        var (ws, clusterId) = await SeedAsync();
        var prd = await GroupAsync(ws, "prd");
        var inDefault = await SecretAsync(ws, null, "default-value");
        var inPrd = await SecretAsync(ws, prd.Id, "prd-value");
        var app = await AppTests.CreateAsync(ws, Chart(clusterId, Ns(), null));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        // Switched to prd but not applied yet: a re-run of the last apply still resolves from default.
        await ApiAssert.Success<AppResponse>(await PutAppAsync(ws, app.Id, Update([prd.Id])));

        var onPrd = await ApiAssert.Success<List<SecretApplyResultResponse>>(await ws.Client.PostAsJsonAsync(
            SecretRequests.Url(ws, $"/{inPrd.Id}/apply"), new ApplySecretRequest([app.Id]), TestJson.Options, Ct));

        Assert.Equal(ApplyItemStatus.Skipped, Assert.Single(onPrd).Status);
        // In use both ways: the current groups resolve prd's, the last apply resolves default's.
        await ApiAssert.Error(await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{inDefault.Id}"), Ct), HttpStatusCode.Conflict, SecretErrors.Codes.InUse);
        await ApiAssert.Error(await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{inPrd.Id}"), Ct), HttpStatusCode.Conflict, SecretErrors.Codes.InUse);
    }

    [Fact]
    public async Task DeleteWorkspace_WithGroupsScopesSecretsAndAttachedApp_RemovesEverything()
    {
        var keep = await TestWorkspace.CreateAsync(api); // never the last workspace
        var ws = await TestWorkspace.CreateAsync(api);
        var clusterId = (await ClusterRequests.CreateAsync(ws)).Id;
        var prd = await GroupAsync(ws, "prd", new VariableGroupScopeRequest(clusterId, "*"));
        await SecretAsync(ws, prd.Id, "prd-value");
        await AppTests.CreateAsync(ws, Chart(clusterId, Ns(), [prd.Id]));

        Assert.Equal(HttpStatusCode.NoContent, (await keep.Client.DeleteAsync($"/api/v1/workspaces/{ws.Id}", Ct)).StatusCode);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        Assert.False(await db.Set<VariableGroup>().AnyAsync(g => g.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<WorkspaceSecret>().AnyAsync(s => s.WorkspaceId == ws.Id, Ct));
        Assert.False(await db.Set<App>().AnyAsync(a => a.WorkspaceId == ws.Id, Ct));
    }

    [Fact]
    public void SecretVersions_LegacyNameToVersion_ReadsAsTheDefaultGroup()
    {
        var workspaceId = Guid.NewGuid();
        var group = Guid.NewGuid();

        var legacy = SecretVersions.Read("""{"DB_PASSWORD":3}""", workspaceId);
        var current = SecretVersions.Read(SecretVersions.Write(new Dictionary<string, AppliedSecret> { ["DB_PASSWORD"] = new(group, 2) }), workspaceId);

        Assert.Equal(new AppliedSecret(workspaceId, 3), legacy["DB_PASSWORD"]);
        Assert.Equal(new AppliedSecret(group, 2), current["DB_PASSWORD"]);
    }

    [Theory]
    [InlineData("*", "anything", true)]
    [InlineData("*-prd", "shop-prd", true)]
    [InlineData("*-prd", "shop-prd-2", false)]
    [InlineData("team-*", "team-a", true)]
    [InlineData("team-*", "a-team-a", false)]
    [InlineData("a*b*c", "axxbyyc", true)]
    [InlineData("a*b*c", "acb", false)]
    [InlineData("shop", "shop", true)]
    [InlineData("shop", "shop-2", false)]
    [InlineData("ab*ba", "aba", false)]
    public void NamespacePattern_IsAnchored(string pattern, string ns, bool expected) =>
        Assert.Equal(expected, NamespacePatterns.Matches(pattern, ns));
}
