using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.WorkspaceTest;

/// <summary>Roles in a workspace (spec 2026-12-15-workspace-members-design).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class WorkspaceMemberTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The role the Api reports, from the workspace itself and from the list: both must agree. Null = not visible at all.</summary>
    private static async Task<string?> RoleAsync(TestWorkspace ws, HttpClient client)
    {
        var listed = (await ApiAssert.Success<List<WorkspaceResponse>>(await client.GetAsync(TestWorkspace.Route, Ct))).SingleOrDefault(w => w.Id == ws.Id);
        var response = await client.GetAsync(ws.Self, Ct);
        if (listed is null)
        {
            await ApiAssert.Error(response, HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
            return null;
        }
        Assert.Equal(listed.Role, (await ApiAssert.Success<WorkspaceResponse>(response)).Role);
        return listed.Role;
    }

    [Fact]
    public async Task SystemAdmin_IsAdminEverywhere_WithoutARow()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        Assert.Equal(WorkspaceRoles.Admin, ws.Workspace.Role);
        Assert.Equal(WorkspaceRoles.Admin, await RoleAsync(ws, ws.Client));
        using var scope = api.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<WorkspaceMember>().AnyAsync(m => m.WorkspaceId == ws.Id, Ct));
    }

    [Fact]
    public async Task Member_HasItsOwnRoleInEachWorkspace()
    {
        var first = await TestWorkspace.CreateAsync(api);
        var second = await TestWorkspace.CreateAsync(api);
        var none = await TestWorkspace.CreateAsync(api);
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await first.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);
        await second.AddMemberAsync(api, user.Id, WorkspaceRoles.User);

        Assert.Equal(WorkspaceRoles.Admin, await RoleAsync(first, client));
        Assert.Equal(WorkspaceRoles.User, await RoleAsync(second, client));
        Assert.Null(await RoleAsync(none, client));
    }

    [Fact]
    public async Task ChangedOrRemovedRole_CountsInAnOpenSession()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        var member = await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);
        Assert.Equal(WorkspaceRoles.Admin, await RoleAsync(ws, client));

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Set<WorkspaceMember>().SingleAsync(m => m.Id == member.Id, Ct);
        stored.ChangeRole(WorkspaceRoles.UserId, "tester", DateTime.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(WorkspaceRoles.User, await RoleAsync(ws, client));

        db.Remove(stored);
        await db.SaveChangesAsync(Ct);
        Assert.Null(await RoleAsync(ws, client));
    }

    [Fact]
    public async Task SecondRowForTheSameUser_IsRefused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.User);

        await Assert.ThrowsAsync<DbUpdateException>(() => ws.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin));
    }

    [Fact]
    public async Task UnknownRole_IsRefused_ByTheEntityAndTheDatabase()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await Assert.ThrowsAsync<ArgumentException>(() => ws.AddMemberAsync(api, user.Id, Roles.SystemAdmin));
        var member = await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.User);

        using var scope = api.Services.CreateScope();
        var members = scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<WorkspaceMember>().Where(m => m.Id == member.Id);
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => members.ExecuteUpdateAsync(s => s.SetProperty(m => m.RoleId, Guid.NewGuid()), Ct));
    }

    [Fact]
    public async Task DeletingAUser_RemovesItsRows()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.User);

        using var scope = api.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.True((await users.DeleteAsync((await users.FindByIdAsync(user.Id.ToString()))!)).Succeeded);

        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<WorkspaceMember>().AnyAsync(m => m.UserId == user.Id, Ct));
    }
}
