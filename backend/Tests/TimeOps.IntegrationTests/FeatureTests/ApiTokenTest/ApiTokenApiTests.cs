using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ApiTokens;
using TimeOps.Contracts.ApiTokens;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ApiTokenTest.ApiTokenRequests;

namespace TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;

/// <summary>Personal access tokens through <c>/api/v1/auth/tokens</c> and <c>/api/v1/admin/tokens</c>.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ApiTokenApiTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_Valid_ReturnsValueOnce()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var before = DateTime.UtcNow;

        var created = await CreateAsync(ws.Client, Request(workspaceIds: [ws.Id], expiresInDays: 30));

        Assert.Equal(48, created.Value.Length);
        Assert.StartsWith(ApiToken.TokenPrefix, created.Value);
        Assert.Equal(created.Value[..ApiToken.DisplayPrefixLength], created.Token.DisplayPrefix);
        Assert.Equal(ApiTokenStatus.Active, created.Token.Status);
        Assert.InRange(created.Token.ExpiresAt, before.AddDays(30).AddMinutes(-1), DateTime.UtcNow.AddDays(30).AddMinutes(1));

        var listJson = await ws.Client.GetStringAsync(Mine, Ct);
        Assert.Contains(created.Token.Id.ToString(), listJson);
        Assert.DoesNotContain(created.Value, listJson);
    }

    [Fact]
    public async Task Create_SelectedWorkspaces_ReturnsTheirNames()
    {
        var ws1 = await TestWorkspace.CreateAsync(api);
        var ws2 = await TestWorkspace.CreateAsync(api);

        var created = await CreateAsync(ws1.Client, Request(workspaceIds: [ws1.Id, ws2.Id], scopes: [ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs]));

        Assert.False(created.Token.AllWorkspaces);
        Assert.Equal([(ws1.Id, ws1.Workspace.Name), (ws2.Id, ws2.Workspace.Name)],
            created.Token.Workspaces.Select(w => (w.Id, w.Name)).OrderBy(w => w.Name == ws2.Workspace.Name));
        Assert.Equal([ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs], created.Token.Scopes);
    }

    public static TheoryData<string> InvalidCases() =>
        ["empty name", "long name", "no scopes", "write scope", "odd expiry", "no workspace", "all with ids"];

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public async Task Create_Invalid_ReturnsValidation(string invalid)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var request = invalid switch
        {
            "empty name" => Request(name: "  ", workspaceIds: [ws.Id]),
            "long name" => Request(name: new string('n', ApiToken.NameMaxLength + 1), workspaceIds: [ws.Id]),
            "no scopes" => Request(workspaceIds: [ws.Id], scopes: []),
            "write scope" => Request(workspaceIds: [ws.Id], scopes: [ApiTokenScopes.McpWrite]),
            "odd expiry" => Request(workspaceIds: [ws.Id], expiresInDays: 45),
            "no workspace" => Request(),
            "all with ids" => Request(workspaceIds: [ws.Id], allWorkspaces: true),
            _ => throw new ArgumentOutOfRangeException(nameof(invalid)),
        };

        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Mine, request, TestJson.Options, Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_AllWorkspacesWithoutWorkspaceIds_Succeeds()
    {
        var client = await api.CreateSignedInClientAsync();
        var body = new StringContent("""{"name":"all-no-ids","scopes":["mcp:read"],"allWorkspaces":true,"expiresInDays":90}""",
            System.Text.Encoding.UTF8, "application/json");

        var created = await ApiAssert.Success<CreatedApiTokenResponse>(await client.PostAsync(Mine, body, Ct));

        Assert.True(created.Token.AllWorkspaces);
    }

    [Fact]
    public async Task Create_UnknownWorkspace_ReturnsWorkspaceNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        await ApiAssert.Error(await client.PostAsJsonAsync(Mine, Request(workspaceIds: [Guid.NewGuid()]), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ApiTokenErrors.Codes.WorkspaceNotFound);
    }

    [Fact]
    public async Task Create_TakenName_ReturnsConflict_UntilRevoked()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var name = $"Claude {Guid.NewGuid():N}";
        var first = await CreateAsync(ws.Client, Request(name: name, workspaceIds: [ws.Id]));

        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Mine, Request(name: $" {name} ", workspaceIds: [ws.Id]), TestJson.Options, Ct),
            HttpStatusCode.Conflict, ApiTokenErrors.Codes.NameTaken);

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync($"{Mine}/{first.Token.Id}", Ct)).StatusCode);
        Assert.Equal(name, (await CreateAsync(ws.Client, Request(name: name, workspaceIds: [ws.Id]))).Token.Name);
    }

    [Fact]
    public async Task Create_OverLimit_ReturnsConflict()
    {
        await using var own = new TimeOpsApiFactory();
        var client = await own.CreateSignedInClientAsync();
        for (var i = 0; i < ApiToken.MaxActivePerUser; i++) await CreateAsync(client, Request(allWorkspaces: true));

        await ApiAssert.Error(await client.PostAsJsonAsync(Mine, Request(allWorkspaces: true), TestJson.Options, Ct),
            HttpStatusCode.Conflict, ApiTokenErrors.Codes.LimitReached);
    }

    [Fact]
    public async Task Create_ForAWorkspaceWithoutARole_AnswersLikeAnUnknownOne()
    {
        var mine = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var (user, client) = await CreateSignedInUserAsync(api);
        await mine.AddMemberAsync(api, user.Id, WorkspaceRoles.User);

        await ApiAssert.Error(await client.PostAsJsonAsync(Mine, Request(workspaceIds: [mine.Id, other.Id]), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ApiTokenErrors.Codes.WorkspaceNotFound);
        await CreateAsync(client, Request(workspaceIds: [mine.Id]));
    }

    [Fact]
    public async Task Revoke_Own_SetsRevoked_AndIsIdempotent()
    {
        var (_, client) = await CreateSignedInUserAsync(api);
        var created = await CreateAsync(client, Request(allWorkspaces: true));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Mine}/{created.Token.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Mine}/{created.Token.Id}", Ct)).StatusCode);

        var listed = Assert.Single(await ListMineAsync(client));
        Assert.Equal(ApiTokenStatus.Revoked, listed.Status);
        Assert.NotNull(listed.RevokedAt);
        Assert.Null(listed.OwnerEmail);
    }

    [Fact]
    public async Task Revoke_Unknown_ReturnsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();

        await ApiAssert.Error(await client.DeleteAsync($"{Mine}/{Guid.NewGuid()}", Ct), HttpStatusCode.NotFound, ApiTokenErrors.Codes.NotFound);
    }

    [Fact]
    public async Task OtherUser_CannotSeeOrRevoke_AndIsNotAdmin()
    {
        var admin = await api.CreateSignedInClientAsync();
        var adminToken = await CreateAsync(admin, Request(allWorkspaces: true));
        var (_, user) = await CreateSignedInUserAsync(api);

        Assert.DoesNotContain(await ListMineAsync(user), t => t.Id == adminToken.Token.Id);
        await ApiAssert.Error(await user.DeleteAsync($"{Mine}/{adminToken.Token.Id}", Ct), HttpStatusCode.NotFound, ApiTokenErrors.Codes.NotFound);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(All, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.DeleteAsync($"{All}/{adminToken.Token.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Admin_ListsAllWithOwner_AndRevokesAny()
    {
        var admin = await api.CreateSignedInClientAsync();
        var (user, client) = await CreateSignedInUserAsync(api);
        var userToken = await CreateAsync(client, Request(allWorkspaces: true));

        var all = await ApiAssert.Success<IReadOnlyList<ApiTokenResponse>>(await admin.GetAsync(All, Ct));
        Assert.Equal(user.Email, all.Single(t => t.Id == userToken.Token.Id).OwnerEmail);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{All}/{userToken.Token.Id}", Ct)).StatusCode);
        Assert.Equal(ApiTokenStatus.Revoked, Assert.Single(await ListMineAsync(client)).Status);
        await ApiAssert.Error(await admin.DeleteAsync($"{All}/{Guid.NewGuid()}", Ct), HttpStatusCode.NotFound, ApiTokenErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Create_And_Revoke_AreAudited_WithoutTheValue()
    {
        var (user, client) = await CreateSignedInUserAsync(api);
        var created = await CreateAsync(client, Request(allWorkspaces: true));
        await client.DeleteAsync($"{Mine}/{created.Token.Id}", Ct);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var events = await db.Set<AuditEvent>().AsNoTracking().Where(e => e.TargetKey == created.Token.Id.ToString()).ToListAsync(Ct);

        Assert.Equal([AuditActions.ApiTokenCreate, AuditActions.ApiTokenRevoke], events.OrderBy(e => e.OccurredAt).Select(e => e.Action));
        Assert.All(events, e =>
        {
            Assert.Equal(AuditCategory.Auth, e.Category);
            Assert.Equal(user.Id, e.ActorUserId);
            Assert.DoesNotContain(created.Value, e.Details ?? "");
            Assert.DoesNotContain(ApiTokenValues.Hash(created.Value), e.Details ?? "");
        });
    }
}
