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
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.RolePermissionTest;

/// <summary>System admins choose what the role <c>user</c> may do. Each test has its own factory: grants are installation-wide.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class RolePermissionApiTests
{
    private static readonly string Route = $"{ApiRoutes.Prefix}{RoleEndpoints.Group}/{WorkspaceRoles.UserId}/permissions";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, params string[] permissions) =>
        client.PutAsJsonAsync(Route, new UpdateRolePermissionsRequest(permissions), Ct);

    private static async Task<List<AuditEvent>> AuditAsync(TimeOpsApiFactory api)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.Action == AuditActions.RolePermissionsUpdate).ToListAsync(Ct);
    }

    [Fact]
    public async Task Update_ReplacesThePermissions_AndIsAuditedOnce()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var before = await ApiAssert.Success<RolePermissionsResponse>(await admin.GetAsync(Route, Ct));
        Assert.Equal([Permissions.Apps.Deploy, Permissions.Builds.Run], before.Permissions);
        Assert.Equal(Permissions.All, before.Available);

        await ApiAssert.Success<RolePermissionsResponse>(await PutAsync(admin, Permissions.Servers.Edit, Permissions.Apps.Deploy));
        await ApiAssert.Success<RolePermissionsResponse>(await PutAsync(admin, Permissions.Apps.Deploy, Permissions.Servers.Edit)); // no change

        var after = await ApiAssert.Success<RolePermissionsResponse>(await admin.GetAsync(Route, Ct));
        Assert.Equal([Permissions.Apps.Deploy, Permissions.Servers.Edit], after.Permissions);
        var entry = Assert.Single(await AuditAsync(api));
        Assert.Equal(WorkspaceRoles.User, entry.TargetName);
        Assert.Contains(Permissions.Servers.Edit, entry.Details, StringComparison.Ordinal);
        Assert.Contains(Permissions.Builds.Run, entry.Details, StringComparison.Ordinal);
        Assert.DoesNotContain(Permissions.Apps.Deploy, entry.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_CountsAtOnce_ForMembersOnly()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var user = await TestMember.CreateAsync(api, ws, WorkspaceRoles.User);
        var admin = await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin);
        Task<HttpResponseMessage> CreateEnvironmentAsync(HttpClient client) => client.PostAsJsonAsync(ws.Url("/environments"), new { }, Ct);

        await ApiAssert.Error(await CreateEnvironmentAsync(user.Client), HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
        await ApiAssert.Success<RolePermissionsResponse>(await PutAsync(ws.Client, Permissions.Environments.Edit));
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateEnvironmentAsync(user.Client)).StatusCode); // past the permission, refused by the form rules

        Assert.Empty((await ApiAssert.Success<RolePermissionsResponse>(await PutAsync(ws.Client))).Permissions);
        await ApiAssert.Error(await CreateEnvironmentAsync(user.Client), HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync(ws.Url("/environments"), Ct)).StatusCode); // reading stays
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateEnvironmentAsync(admin.Client)).StatusCode); // admins keep everything
    }

    [Fact]
    public async Task OnlySystemAdmins_ReadOrChangeIt()
    {
        await using var api = new TimeOpsApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var admin = await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Client.GetAsync(Route, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(admin.Client, [.. Permissions.All])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PutAsync(api.CreateClient())).StatusCode);
        Assert.Empty(await AuditAsync(api));
    }

    [Fact]
    public async Task Update_UnknownRepeatedOrMissing_IsRefused()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();

        foreach (var response in new[]
                 {
                     await PutAsync(admin, "apps.unknown"),
                     await PutAsync(admin, Permissions.Apps.Edit, Permissions.Apps.Edit),
                     await PutAsync(admin, null!, Permissions.Apps.Edit),
                     await admin.PutAsJsonAsync(Route, new { permissions = (string[]?)null }, Ct),
                 })
            await ApiAssert.Error(response, HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Empty(await AuditAsync(api));
    }

    [Fact]
    public async Task ChangeOfStaleGrants_WritesNothing()
    {
        await using var api = new TimeOpsApiFactory();
        _ = await api.CreateSignedInClientAsync();
        using var scope = api.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRolePermissionRepository>();

        // Granted meanwhile, and removed meanwhile: the other half of the change must not be saved either.
        Assert.False(await repository.TryChangeAsync(WorkspaceRoles.UserId, [Permissions.Apps.Edit, Permissions.Apps.Deploy], [], Ct));
        Assert.False(await repository.TryChangeAsync(WorkspaceRoles.UserId, [Permissions.Apps.Edit], [Permissions.Files.Use], Ct));

        Assert.Equal(new HashSet<string> { Permissions.Apps.Deploy, Permissions.Builds.Run }, await repository.ListAsync(WorkspaceRoles.UserId, Ct));
    }

    [Fact]
    public async Task RemovingTheTerminalPermission_ClosesTerminalsOfUsers_NotOfAdmins()
    {
        await using var api = new ServerApiFactory();
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        await ApiAssert.Success<RolePermissionsResponse>(await PutAsync(ws.Client, Permissions.Terminal.Use, Permissions.Apps.Deploy));
        var user = await TestMember.CreateAsync(api, ws, WorkspaceRoles.User);
        var admin = await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin);
        await using var userHub = await TerminalHubClient.ConnectAsync(api, user.Cookie);
        await using var adminHub = await TerminalHubClient.ConnectAsync(api, admin.Cookie);
        var userTerminal = (await userHub.OpenAsync(ws, server.Id)).SessionId!.Value;
        var adminTerminal = (await adminHub.OpenAsync(ws, server.Id)).SessionId!.Value;
        await userHub.WaitForOutputAsync(userTerminal, FakeTerminal.Prompt);

        await ApiAssert.Success<RolePermissionsResponse>(await PutAsync(ws.Client, Permissions.Terminal.Use)); // another one removed
        Assert.False(userHub.Closed(userTerminal).Task.IsCompleted);
        await ApiAssert.Success<RolePermissionsResponse>(await PutAsync(ws.Client));

        await userHub.Closed(userTerminal).Task.WaitAsync(WaitLimit, Ct);
        Assert.False(adminHub.Closed(adminTerminal).Task.IsCompleted);
        Assert.Equal(WorkspaceErrors.Codes.PermissionRequired, (await userHub.OpenAsync(ws, server.Id)).ErrorCode);
    }
}
