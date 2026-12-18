using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.RolePermissions;
using TimeOps.Application.Features.Users;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Auth;
using TimeOps.Contracts.Users;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.UserTest;

/// <summary>System admins list and create users with their roles (docs/api/users.md).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class UserTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Route = ApiRoutes.Prefix + UserEndpoints.Group;
    private const string Password = "Typed-Passw0rd!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewEmail() => $"{Guid.NewGuid():N}@timeops.test";

    private static CreateUserRequest Member(params UserWorkspaceRoleRequest[] roles) => new(NewEmail(), Password, false, roles);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, CreateUserRequest request) => client.PostAsJsonAsync(Route, request, Ct);

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = api.CreateClient();
        (await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(email, Password, false), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task Create_Member_SignsInWithTheTypedPassword_AndHasItsRoles()
    {
        var first = await TestWorkspace.CreateAsync(api);
        var second = await TestWorkspace.CreateAsync(api);
        var request = Member(new(first.Id, WorkspaceRoles.Admin), new(second.Id, WorkspaceRoles.User));

        var created = await ApiAssert.Success<UserResponse>(await PostAsync(first.Client, request));

        Assert.False(created.IsSystemAdmin);
        Assert.Equal(request.Email, created.Email);
        var client = await SignInAsync(request.Email);
        var workspaces = await ApiAssert.Success<List<WorkspaceResponse>>(await client.GetAsync(TestWorkspace.Route, Ct));
        Assert.Equal(WorkspaceRoles.Admin, workspaces.Single(w => w.Id == first.Id).Role);
        Assert.Equal(WorkspaceRoles.User, workspaces.Single(w => w.Id == second.Id).Role);

        var listed = (await ApiAssert.Success<List<UserResponse>>(await first.Client.GetAsync(Route, Ct))).Single(u => u.Id == created.Id);
        Assert.Equal(
            new HashSet<UserWorkspaceRoleResponse> { new(first.Id, first.Workspace.Name, WorkspaceRoles.Admin), new(second.Id, second.Workspace.Name, WorkspaceRoles.User) },
            listed.Workspaces.ToHashSet());
    }

    [Fact]
    public async Task Create_SystemAdmin_CanManageUsersToo()
    {
        var admin = await api.CreateSignedInClientAsync();
        var request = new CreateUserRequest(NewEmail(), Password, true, []);

        Assert.True((await ApiAssert.Success<UserResponse>(await PostAsync(admin, request))).IsSystemAdmin);

        var users = await ApiAssert.Success<List<UserResponse>>(await (await SignInAsync(request.Email)).GetAsync(Route, Ct));
        Assert.True(users.Single(u => u.Email == request.Email).IsSystemAdmin);
        Assert.True(users.Single(u => u.Email == TimeOpsApiFactory.AdminEmail).IsSystemAdmin);
    }

    [Fact]
    public async Task WorkspaceAdmin_CannotListOrCreate()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(client, new CreateUserRequest(NewEmail(), Password, true, []))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(Route, Ct)).StatusCode);
    }

    /// <summary>
    /// The email is shown in the users list, the members of a workspace and the audit: a format check accepts
    /// <c>\u202E</c> or <c>\0</c> around the <c>@</c>, so it also follows the display-text rule (SEC-54).
    /// </summary>
    [Theory]
    [InlineData("admin\u202Emoc.evil@timeops.test")]
    [InlineData("a\u2067b\u2069@timeops.test")]
    [InlineData("admin\u200B@timeops.test")]
    [InlineData("admin@timeops.test\0")]
    public async Task Create_EmailWithControlOrInvisibleCharacter_IsRefused(string email)
    {
        var admin = await api.CreateSignedInClientAsync();

        var error = await ApiAssert.Error(
            await PostAsync(admin, new CreateUserRequest(email, Password, true, [])), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Equal(["email"], error.Details!.Keys);
    }

    [Fact]
    public async Task Create_RefusedPasswordOrEmail_NamesTheField_AndSavesNothing()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var weak = Member(new UserWorkspaceRoleRequest(ws.Id, WorkspaceRoles.User)) with { Password = "onlylowercase" };
        var taken = weak with { Email = TimeOpsApiFactory.AdminEmail.ToUpperInvariant(), Password = Password };

        var password = await ApiAssert.Error(await PostAsync(ws.Client, weak), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Equal(["password"], password.Details!.Keys);
        var email = await ApiAssert.Error(await PostAsync(ws.Client, taken), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Equal(["email"], email.Details!.Keys);

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Users.AnyAsync(u => u.Email == weak.Email, Ct));
        Assert.False(await db.Set<WorkspaceMember>().AnyAsync(m => m.WorkspaceId == ws.Id, Ct));
    }

    [Fact]
    public async Task Create_WrongRoles_AreRefused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var role = new UserWorkspaceRoleRequest(ws.Id, WorkspaceRoles.User);
        CreateUserRequest[] invalid =
        [
            Member(), // no role at all
            Member(role with { Role = " " }),
            Member(role, role with { Role = WorkspaceRoles.Admin }), // two roles in one workspace
            Member(role) with { IsSystemAdmin = true },
            Member() with { Workspaces = null! },
        ];

        foreach (var request in invalid)
        {
            var error = await ApiAssert.Error(await PostAsync(ws.Client, request), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
            Assert.Equal(["workspaces"], error.Details!.Keys);
        }
        await ApiAssert.Error(await PostAsync(ws.Client, Member(role with { WorkspaceId = Guid.NewGuid() })), HttpStatusCode.NotFound,
            WorkspaceErrors.Codes.NotFound);
        // Unknown, and the installation-wide role, which is a flag of the request and no workspace role.
        foreach (var name in new[] { "owner", Roles.SystemAdmin })
            await ApiAssert.Error(await PostAsync(ws.Client, Member(role with { Role = name })), HttpStatusCode.NotFound, RoleErrors.Codes.NotFound);
    }

    private static Task<HttpResponseMessage> PutRolesAsync(HttpClient client, Guid userId, UpdateUserRolesRequest request) =>
        client.PutAsJsonAsync($"{Route}/{userId}/roles", request, Ct);

    [Fact]
    public async Task UpdateRoles_ReplacesWorkspaceRoles_InAnOpenSession()
    {
        var changed = await TestWorkspace.CreateAsync(api);
        var removed = await TestWorkspace.CreateAsync(api);
        var added = await TestWorkspace.CreateAsync(api);
        var request = Member(new(changed.Id, WorkspaceRoles.User), new(removed.Id, WorkspaceRoles.Admin));
        var user = await ApiAssert.Success<UserResponse>(await PostAsync(changed.Client, request));
        var client = await SignInAsync(request.Email);

        var updated = await ApiAssert.Success<UserResponse>(await PutRolesAsync(changed.Client, user.Id,
            new UpdateUserRolesRequest(false, [new(changed.Id, WorkspaceRoles.Admin), new(added.Id, WorkspaceRoles.User)])));

        Assert.Equal(2, updated.Workspaces.Count);
        var roles = (await ApiAssert.Success<List<WorkspaceResponse>>(await client.GetAsync(TestWorkspace.Route, Ct))).ToDictionary(w => w.Id, w => w.Role);
        Assert.Equal((WorkspaceRoles.Admin, WorkspaceRoles.User), (roles[changed.Id], roles[added.Id]));
        Assert.DoesNotContain(removed.Id, roles.Keys);

        using var scope = api.Services.CreateScope();
        var entry = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .SingleAsync(e => e.Action == AuditActions.UserRolesUpdate && e.TargetKey == user.Id.ToString(), Ct);
        Assert.Contains($"{changed.Id}:admin", entry.Details);
    }

    [Fact]
    public async Task UpdateRoles_SystemAdmin_IsGivenAndTakenAtOnce()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var role = new UserWorkspaceRoleRequest(ws.Id, WorkspaceRoles.User);
        var request = Member(role);
        var user = await ApiAssert.Success<UserResponse>(await PostAsync(ws.Client, request));
        var client = await SignInAsync(request.Email); // the same session all along

        var promoted = await ApiAssert.Success<UserResponse>(await PutRolesAsync(ws.Client, user.Id, new UpdateUserRolesRequest(true, [])));
        Assert.True(promoted.IsSystemAdmin);
        Assert.Empty(promoted.Workspaces);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Route, Ct)).StatusCode);

        await ApiAssert.Success<UserResponse>(await PutRolesAsync(ws.Client, user.Id, new UpdateUserRolesRequest(false, [role])));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route, Ct)).StatusCode);

        // Signed in as a system admin, so the cookie itself says so: still refused once the role is gone.
        await ApiAssert.Success<UserResponse>(await PutRolesAsync(ws.Client, user.Id, new UpdateUserRolesRequest(true, [])));
        var asAdmin = await SignInAsync(request.Email);
        await ApiAssert.Success<UserResponse>(await PutRolesAsync(ws.Client, user.Id, new UpdateUserRolesRequest(false, [role])));
        Assert.Equal(HttpStatusCode.Forbidden, (await asAdmin.GetAsync(Route, Ct)).StatusCode);
    }

    [Fact]
    public async Task UpdateRoles_OwnUnknownOrInvalid_IsRefused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var role = new UserWorkspaceRoleRequest(ws.Id, WorkspaceRoles.User);
        var valid = new UpdateUserRolesRequest(false, [role]);
        var me = await ApiAssert.Success<CurrentUserResponse>(await ws.Client.GetAsync(ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Me, Ct));
        var request = Member(role);
        var user = await ApiAssert.Success<UserResponse>(await PostAsync(ws.Client, request));

        await ApiAssert.Error(await PutRolesAsync(ws.Client, me.Id, valid), HttpStatusCode.Conflict, UserErrors.Codes.OwnRoles);
        await ApiAssert.Error(await PutRolesAsync(ws.Client, Guid.NewGuid(), valid), HttpStatusCode.NotFound, UserErrors.Codes.NotFound);
        await ApiAssert.Error(await PutRolesAsync(ws.Client, user.Id, new UpdateUserRolesRequest(false, [])), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PutRolesAsync(ws.Client, user.Id, new UpdateUserRolesRequest(false, [role with { WorkspaceId = Guid.NewGuid() }])),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutRolesAsync(await SignInAsync(request.Email), me.Id, valid)).StatusCode);
    }

    [Fact]
    public async Task Create_IsAudited_WithoutThePassword()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await ApiAssert.Success<UserResponse>(await PostAsync(ws.Client, Member(new UserWorkspaceRoleRequest(ws.Id, WorkspaceRoles.User))));

        using var scope = api.Services.CreateScope();
        var entry = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .SingleAsync(e => e.Action == AuditActions.UserCreate && e.TargetKey == created.Id.ToString(), Ct);
        Assert.Equal(TimeOpsApiFactory.AdminEmail, entry.ActorName);
        Assert.Contains($"{ws.Id}:user", entry.Details);
        Assert.DoesNotContain(Password, entry.Details);
    }
}
