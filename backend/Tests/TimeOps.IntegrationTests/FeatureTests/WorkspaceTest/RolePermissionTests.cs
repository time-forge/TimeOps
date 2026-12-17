using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Extensions;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.WorkspaceTest;

/// <summary>User → role in the workspace → permissions. Each test has its own factory: grants are installation-wide.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class RolePermissionTests
{
    private const string Migration = "_AddRolePermissions";
    private static readonly string[] UserDefaults = [Permissions.Apps.Deploy, Permissions.Builds.Run];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The scope's current user; null = nobody signed in.</summary>
    private sealed class FakeActor : ICurrentActor
    {
        public Guid? UserId { get; set; }
        public string? Name => null;
        public string? TraceId => null;
    }

    private static TimeOpsApiFactory Start() => TimeOpsApiFactory.WithServices(s =>
    {
        s.AddScoped<FakeActor>();
        s.Replace(ServiceDescriptor.Scoped<ICurrentActor>(sp =>
            sp.GetRequiredService<FakeActor>() is { UserId: not null } fake ? fake : new TimeOps.Api.Configs.HttpCurrentActor(
                sp.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>())));
    });

    private static async Task<IReadOnlySet<string>> PermissionsOfAsync(TimeOpsApiFactory api, Guid? userId, Guid workspaceId)
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<FakeActor>().UserId = userId;
        return await scope.ServiceProvider.GetRequiredService<IWorkspaceAccessService>().ListPermissionsAsync(workspaceId, Ct);
    }

    [Fact]
    public void Catalog_HoldsEveryConstantOnce_AsFeatureAction()
    {
        var constants = typeof(Permissions).GetNestedTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static)).Select(f => (string)f.GetRawConstantValue()!).ToList();

        Assert.Equal(constants.Order(), Permissions.All.Order());
        Assert.Equal(constants.Count, constants.Distinct().Count());
        Assert.All(constants, p => Assert.Matches("^[a-z]+\\.[a-z_]+$", p));
        Assert.All(constants, p => Assert.True(p.Length <= Permissions.MaxLength));
    }

    [Fact]
    public async Task Permissions_FollowTheRoleInThatWorkspace()
    {
        await using var api = Start();
        var first = await TestWorkspace.CreateAsync(api);
        var second = await TestWorkspace.CreateAsync(api);
        var none = await TestWorkspace.CreateAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await first.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);
        await second.AddMemberAsync(api, user.Id, WorkspaceRoles.User);

        Assert.Equal(Permissions.All.ToHashSet(), await PermissionsOfAsync(api, user.Id, first.Id));
        Assert.Equal(UserDefaults.ToHashSet(), await PermissionsOfAsync(api, user.Id, second.Id));
        Assert.Empty(await PermissionsOfAsync(api, user.Id, none.Id));
        Assert.Empty(await PermissionsOfAsync(api, null, first.Id));
    }

    [Fact]
    public async Task SystemAdmin_HoldsEverything_Everywhere()
    {
        await using var api = Start();
        var ws = await TestWorkspace.CreateAsync(api);
        using var scope = api.Services.CreateScope();
        var admin = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync(Ct);

        Assert.Equal(Permissions.All.ToHashSet(), await PermissionsOfAsync(api, admin.Id, ws.Id));
    }

    [Fact]
    public async Task ChangedGrants_CountAtOnce_AndSurviveARestart()
    {
        await using var api = Start();
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.User);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Set<RolePermission>().Where(p => p.Permission == Permissions.Builds.Run).ExecuteDeleteAsync(Ct);
            db.Add(new RolePermission(WorkspaceRoles.UserId, Permissions.Apps.Edit));
            await db.SaveChangesAsync(Ct);
        }

        string[] expected = [Permissions.Apps.Deploy, Permissions.Apps.Edit];
        Assert.Equal(expected.ToHashSet(), await PermissionsOfAsync(api, user.Id, ws.Id));
        await api.Services.InitializeTimeOpsDatabaseAsync(Ct); // what a start does
        Assert.Equal(expected.ToHashSet(), await PermissionsOfAsync(api, user.Id, ws.Id));
    }

    [Fact]
    public void UnknownPermission_IsRefused() =>
        Assert.Throws<ArgumentException>(() => new RolePermission(WorkspaceRoles.UserId, "apps.unknown"));

    /// <summary>Down and up again over real rows: both directions must carry the roles over.</summary>
    [Fact]
    public async Task Migration_KeepsEveryMembersRole()
    {
        await using var api = Start();
        var first = await TestWorkspace.CreateAsync(api);
        var second = await TestWorkspace.CreateAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await first.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);
        await second.AddMemberAsync(api, user.Id, WorkspaceRoles.User);

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var before = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith(Migration, StringComparison.Ordinal)).Last();
            await db.GetService<IMigrator>().MigrateAsync(before, cancellationToken: Ct);
            var old = await db.Database.SqlQueryRaw<string>("SELECT role AS \"Value\" FROM workspace_members").ToListAsync(Ct);
            Assert.Equal([WorkspaceRoles.Admin, WorkspaceRoles.User], old.Order());
        }
        await api.Services.InitializeTimeOpsDatabaseAsync(Ct);

        using var after = api.Services.CreateScope();
        var rows = await after.ServiceProvider.GetRequiredService<AppDbContext>().Set<WorkspaceMember>().AsNoTracking().ToListAsync(Ct);
        Assert.Equal(WorkspaceRoles.AdminId, rows.Single(m => m.WorkspaceId == first.Id).RoleId);
        Assert.Equal(WorkspaceRoles.UserId, rows.Single(m => m.WorkspaceId == second.Id).RoleId);
        Assert.Equal(UserDefaults.ToHashSet(), await PermissionsOfAsync(api, user.Id, second.Id));
    }
}
