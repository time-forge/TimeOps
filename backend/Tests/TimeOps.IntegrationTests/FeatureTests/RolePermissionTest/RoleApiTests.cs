using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.RolePermissions;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.RolePermissions;
using TimeOps.Contracts.Users;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.RolePermissionTest;

/// <summary>System admins add, rename and delete roles. Each test has its own factory: roles are installation-wide.</summary>
public sealed class RoleApiTests
{
    private const string Route = ApiRoutes.Prefix + RoleEndpoints.Group;
    private const string UsersRoute = ApiRoutes.Prefix + "/admin/users";
    private const string Name = "Developer";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string? name) =>
        client.PostAsJsonAsync(Route, new CreateRoleRequest(name!), Ct);

    private static async Task<RoleResponse> CreateAsync(HttpClient client, string name = Name) =>
        await ApiAssert.Success<RoleResponse>(await PostAsync(client, name));

    private static Task<HttpResponseMessage> RenameAsync(HttpClient client, Guid roleId, string name) =>
        client.PutAsJsonAsync($"{Route}/{roleId}", new UpdateRoleRequest(name), Ct);

    private static Task<HttpResponseMessage> GrantAsync(HttpClient client, Guid roleId, params string[] permissions) =>
        client.PutAsJsonAsync($"{Route}/{roleId}/permissions", new UpdateRolePermissionsRequest(permissions), Ct);

    private static Task<HttpResponseMessage> AssignAsync(TestWorkspace ws, Guid userId, string role) =>
        ws.Client.PutAsJsonAsync($"{UsersRoute}/{userId}/roles",
            new UpdateUserRolesRequest(false, [new UserWorkspaceRoleRequest(ws.Id, role)]), Ct);

    private static async Task<List<RoleResponse>> ListAsync(HttpClient client) =>
        await ApiAssert.Success<List<RoleResponse>>(await client.GetAsync(Route, Ct));

    private static async Task<List<AuditEvent>> AuditAsync(TimeOpsApiFactory api)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.TargetType == RoleAudit.TargetType).OrderBy(e => e.Id).ToListAsync(Ct);
    }

    [Fact]
    public async Task List_SystemRolesFirst_WithTheirUsers()
    {
        await using var api = new TimeOpsApiFactory();
        var first = await TestWorkspace.CreateAsync(api);
        var second = await TestWorkspace.CreateAsync(api);
        var member = await TestMember.CreateAsync(api, first, WorkspaceRoles.User);
        await second.AddMemberAsync(api, member.UserId, WorkspaceRoles.User); // one user, counted once
        await CreateAsync(first.Client, "Viewer");
        await CreateAsync(first.Client, "auditor");

        var roles = await ListAsync(first.Client);

        Assert.Equal([Roles.SystemAdmin, WorkspaceRoles.Admin, WorkspaceRoles.User, "auditor", "Viewer"], roles.Select(r => r.Name));
        Assert.Equal([true, true, true, false, false], roles.Select(r => r.IsSystem));
        Assert.Equal([true, true, false, false, false], roles.Select(r => r.HoldsEveryPermission));
        Assert.Equal([false, true, true, true, true], roles.Select(r => r.IsWorkspaceRole));
        Assert.Equal([1, 0, 1, 0, 0], roles.Select(r => r.UserCount));
    }

    [Fact]
    public async Task NewRole_OnlyReads_UntilPermissionsAreGranted()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var member = await TestMember.CreateAsync(api, ws, role: null);
        var plain = await TestMember.CreateAsync(api, ws, WorkspaceRoles.User);
        var role = await CreateAsync(ws.Client, $"  {Name} ");
        Assert.Equal(Name, role.Name);
        Task<HttpResponseMessage> CreateEnvironmentAsync(HttpClient client) => client.PostAsJsonAsync(ws.Url("/environments"), new { }, Ct);

        var assigned = await ApiAssert.Success<UserResponse>(await AssignAsync(ws, member.UserId, Name));
        Assert.Equal(Name, Assert.Single(assigned.Workspaces).Role);
        Assert.Equal(Name, (await ApiAssert.Success<WorkspaceResponse>(await member.Client.GetAsync(ws.Self, Ct))).Role);
        Assert.Equal(HttpStatusCode.OK, (await member.Client.GetAsync(ws.Url("/environments"), Ct)).StatusCode);
        await ApiAssert.Error(await CreateEnvironmentAsync(member.Client), HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);

        await ApiAssert.Success<RolePermissionsResponse>(await GrantAsync(ws.Client, role.Id, Permissions.Environments.Edit));
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateEnvironmentAsync(member.Client)).StatusCode); // past the permission
        await ApiAssert.Error(await CreateEnvironmentAsync(plain.Client), HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired); // another role
    }

    [Fact]
    public async Task Rename_KeepsUsersAndPermissions_AndChangesAreAudited()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var member = await TestMember.CreateAsync(api, ws, role: null);
        var role = await CreateAsync(ws.Client);
        await ws.AddMemberAsync(api, member.UserId, role.Id);
        await ApiAssert.Success<RolePermissionsResponse>(await GrantAsync(ws.Client, role.Id, Permissions.Apps.Edit));

        await ApiAssert.Success<RoleResponse>(await RenameAsync(ws.Client, role.Id, "DEVELOPER")); // only the case
        var renamed = await ApiAssert.Success<RoleResponse>(await RenameAsync(ws.Client, role.Id, "Engineer"));
        await ApiAssert.Success<RoleResponse>(await RenameAsync(ws.Client, role.Id, "Engineer")); // no change

        Assert.Equal((role.Id, "Engineer", 1), (renamed.Id, renamed.Name, renamed.UserCount));
        Assert.Equal("Engineer", (await ApiAssert.Success<WorkspaceResponse>(await member.Client.GetAsync(ws.Self, Ct))).Role);
        Assert.Equal([Permissions.Apps.Edit],
            (await ApiAssert.Success<RolePermissionsResponse>(await ws.Client.GetAsync($"{Route}/{role.Id}/permissions", Ct))).Permissions);
        var audit = await AuditAsync(api);
        Assert.Equal([AuditActions.RoleCreate, AuditActions.RolePermissionsUpdate, AuditActions.RoleUpdate, AuditActions.RoleUpdate],
            audit.Select(e => e.Action));
        Assert.Contains("DEVELOPER", audit[^1].Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_RefusedWhileUsed_ThenRemovesTheGrants()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var member = await TestMember.CreateAsync(api, ws, role: null);
        var role = await CreateAsync(ws.Client);
        await ws.AddMemberAsync(api, member.UserId, role.Id);
        await ApiAssert.Success<RolePermissionsResponse>(await GrantAsync(ws.Client, role.Id, Permissions.Apps.Edit));

        var inUse = await ApiAssert.Error(await ws.Client.DeleteAsync($"{Route}/{role.Id}", Ct), HttpStatusCode.Conflict, RoleErrors.Codes.InUse);
        Assert.StartsWith("1 user has", inUse.Message, StringComparison.Ordinal);
        Assert.Equal(Name, (await ApiAssert.Success<WorkspaceResponse>(await member.Client.GetAsync(ws.Self, Ct))).Role);

        await ApiAssert.Success<UserResponse>(await AssignAsync(ws, member.UserId, WorkspaceRoles.User));
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync($"{Route}/{role.Id}", Ct)).StatusCode);

        Assert.DoesNotContain(await ListAsync(ws.Client), r => r.Id == role.Id);
        using var scope = api.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IRolePermissionRepository>().ListAsync(role.Id, Ct));
        Assert.Equal(AuditActions.RoleDelete, (await AuditAsync(api))[^1].Action);
        await ApiAssert.Error(await AssignAsync(ws, member.UserId, Name), HttpStatusCode.NotFound, RoleErrors.Codes.NotFound);
    }

    [Fact]
    public async Task SystemRoles_AreNeverRenamedOrDeleted_AndAdminsKeepEverything()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();

        foreach (var role in (await ListAsync(admin)).Where(r => r.IsSystem))
        {
            await ApiAssert.Error(await RenameAsync(admin, role.Id, "Other"), HttpStatusCode.Conflict, RoleErrors.Codes.IsSystem);
            await ApiAssert.Error(await admin.DeleteAsync($"{Route}/{role.Id}", Ct), HttpStatusCode.Conflict, RoleErrors.Codes.IsSystem);
            if (!role.HoldsEveryPermission) continue;
            Assert.Equal(Permissions.All,
                (await ApiAssert.Success<RolePermissionsResponse>(await admin.GetAsync($"{Route}/{role.Id}/permissions", Ct))).Permissions);
            await ApiAssert.Error(await GrantAsync(admin, role.Id), HttpStatusCode.Conflict, RoleErrors.Codes.PermissionsFixed);
        }

        Assert.Equal(Roles.System, (await ListAsync(admin)).Select(r => r.Name));
        Assert.Empty(await AuditAsync(api));
    }

    [Fact]
    public async Task WrongNamesAndUnknownRoles_AreRefused()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var role = await CreateAsync(admin);
        var other = await CreateAsync(admin, "Viewer");

        foreach (var name in new[] { null, "  ", "a\nb", new string('a', Role.NameMaxLength + 1) })
            await ApiAssert.Error(await PostAsync(admin, name), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        foreach (var name in new[] { "developer", "ADMIN", "User", "System Admin" })
            await ApiAssert.Error(await PostAsync(admin, name), HttpStatusCode.Conflict, RoleErrors.Codes.NameTaken);
        await ApiAssert.Error(await RenameAsync(admin, other.Id, "developer"), HttpStatusCode.Conflict, RoleErrors.Codes.NameTaken);

        var unknown = Guid.NewGuid();
        foreach (var response in new[]
                 {
                     await admin.GetAsync($"{Route}/{unknown}", Ct),
                     await RenameAsync(admin, unknown, "Other"),
                     await admin.DeleteAsync($"{Route}/{unknown}", Ct),
                     await admin.GetAsync($"{Route}/{unknown}/permissions", Ct),
                     await GrantAsync(admin, unknown, Permissions.Apps.Edit),
                 })
            await ApiAssert.Error(response, HttpStatusCode.NotFound, RoleErrors.Codes.NotFound);
        Assert.Equal([Name, "Viewer"], (await ListAsync(admin)).Where(r => !r.IsSystem).Select(r => r.Name));
    }

    [Fact]
    public async Task OnlySystemAdmins_ManageRoles()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var role = await CreateAsync(ws.Client);
        var admin = await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin);

        foreach (var response in new[]
                 {
                     await admin.Client.GetAsync(Route, Ct),
                     await admin.Client.GetAsync($"{Route}/{role.Id}", Ct),
                     await PostAsync(admin.Client, "Other"),
                     await RenameAsync(admin.Client, role.Id, "Other"),
                     await admin.Client.DeleteAsync($"{Route}/{role.Id}", Ct),
                     await GrantAsync(admin.Client, role.Id, [.. Permissions.All]),
                 })
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(Route, Ct)).StatusCode);
    }

    [Fact]
    public async Task RemovingTheTerminalPermission_ClosesTerminalsOfThatRoleOnly()
    {
        await using var api = new ServerApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerTest.ServerRequests.CreateAsync(ws, Create(NewHost()));
        var role = await CreateAsync(ws.Client);
        await ApiAssert.Success<RolePermissionsResponse>(await GrantAsync(ws.Client, role.Id, Permissions.Terminal.Use));
        await ApiAssert.Success<RolePermissionsResponse>(await GrantAsync(ws.Client, WorkspaceRoles.UserId, Permissions.Terminal.Use));
        var member = await TestMember.CreateAsync(api, ws, role: null);
        await ws.AddMemberAsync(api, member.UserId, role.Id);
        var user = await TestMember.CreateAsync(api, ws, WorkspaceRoles.User);
        await using var memberHub = await TerminalHubClient.ConnectAsync(api, member.Cookie);
        await using var userHub = await TerminalHubClient.ConnectAsync(api, user.Cookie);
        var memberTerminal = (await memberHub.OpenAsync(ws, server.Id)).SessionId!.Value;
        var userTerminal = (await userHub.OpenAsync(ws, server.Id)).SessionId!.Value;

        await ApiAssert.Success<RolePermissionsResponse>(await GrantAsync(ws.Client, role.Id));

        await memberHub.Closed(memberTerminal).Task.WaitAsync(WaitLimit, Ct);
        Assert.False(userHub.Closed(userTerminal).Task.IsCompleted);
    }
}
