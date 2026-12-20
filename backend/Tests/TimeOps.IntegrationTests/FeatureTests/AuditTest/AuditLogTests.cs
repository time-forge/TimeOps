using System.Net;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Audit;
using TimeOps.Contracts.Audit;
using TimeOps.IntegrationTests.FeatureTests.CredentialTest;
using TimeOps.IntegrationTests.FeatureTests.EnvironmentTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AuditTest;

/// <summary>The audit log read: newest first, keyset cursor, filters, workspace isolation.</summary>
public sealed class AuditLogTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<AuditEventPageResponse> PageAsync(TestWorkspace ws, string query = "") =>
        await ApiAssert.Success<AuditEventPageResponse>(await ws.Client.GetAsync(ws.Url(AuditEndpoints.Group + query), Ct));

    private static async Task SeedAsync(TestWorkspace ws)
    {
        await CredentialRequests.CreateAsync(ws, CredentialRequests.TokenRequest("first"));
        await CredentialRequests.CreateAsync(ws, CredentialRequests.TokenRequest("second"));
        await EnvironmentRequests.CreateAsync(ws, EnvironmentRequests.Create("dev"));
    }

    [Fact]
    public async Task List_NewestFirst_PagesWithCursor()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SeedAsync(ws);

        var first = await PageAsync(ws, "?pageSize=2");
        Assert.Equal(["dev", "second"], first.Items.Select(e => e.TargetName));
        Assert.NotNull(first.NextCursor);
        var second = await PageAsync(ws, $"?pageSize=2&cursor={first.NextCursor}");
        // The oldest event is the workspace's own creation (workspace.create).
        Assert.Equal(["first", ws.Workspace.Name], second.Items.Select(e => e.TargetName));
        Assert.Equal("workspace.create", second.Items[1].Action);
        Assert.Null(second.NextCursor);
        Assert.Equal("credential.create", second.Items[0].Action);
        Assert.Equal("credential", second.Items[0].Category);
        Assert.Equal(TimeOpsApiFactory.AdminEmail, second.Items[0].ActorName);
    }

    [Fact]
    public async Task List_FilterByCategoryAndSearch()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SeedAsync(ws);

        Assert.Equal(["dev"], (await PageAsync(ws, "?category=environment")).Items.Select(e => e.TargetName));
        Assert.Equal(["second"], (await PageAsync(ws, "?search=sec")).Items.Select(e => e.TargetName));
    }

    [Fact]
    public async Task List_OutsideTheRange_IsEmpty()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SeedAsync(ws);
        var from = DateTime.UtcNow.AddDays(1).ToString("O");
        var to = DateTime.UtcNow.AddDays(2).ToString("O");

        Assert.Empty((await PageAsync(ws, $"?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}")).Items);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task List_OtherWorkspace_SeesNothingOfIt()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        await SeedAsync(owner);

        // Only its own creation: nothing of the owner's workspace.
        var only = Assert.Single((await PageAsync(other)).Items);
        Assert.Equal("workspace.create", only.Action);
        Assert.Equal(other.Id.ToString(), only.TargetKey);
    }

    [Theory]
    [InlineData("?cursor=not-a-cursor", AuditErrors.Codes.CursorInvalid)]
    [InlineData("?category=nope", CommonErrors.Codes.ValidationFailed)]
    [InlineData("?pageSize=0", CommonErrors.Codes.ValidationFailed)]
    [InlineData("?from=2026-01-01T00:00:00Z&to=2026-12-01T00:00:00Z", CommonErrors.Codes.ValidationFailed)]
    public async Task List_BadQuery_ReturnsBadRequest(string query, string code)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ApiAssert.Error(await ws.Client.GetAsync(ws.Url(AuditEndpoints.Group + query), Ct), HttpStatusCode.BadRequest, code);
    }
}
