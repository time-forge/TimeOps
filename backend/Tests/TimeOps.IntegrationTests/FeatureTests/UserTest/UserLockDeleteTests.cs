using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Features.ApiTokens;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Users;
using TimeOps.Contracts.Auth;
using TimeOps.Contracts.Users;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.UserTest;

/// <summary>System admins lock, unlock and delete users; it counts from the user's next request (docs/api/users.md).</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class UserLockDeleteTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Route = ApiRoutes.Prefix + UserEndpoints.Group;
    private const string Me = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Me;
    private const string WrongPassword = "Wrong-Passw0rd!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> LockAsync(HttpClient client, Guid userId) => client.PostAsync($"{Route}/{userId}/lock", null, Ct);

    private static Task<HttpResponseMessage> UnlockAsync(HttpClient client, Guid userId) => client.PostAsync($"{Route}/{userId}/unlock", null, Ct);

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, Guid userId) => client.DeleteAsync($"{Route}/{userId}", Ct);

    private static void NoContent(HttpResponseMessage response) => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

    private Task<HttpResponseMessage> LoginAsync(User user, string password = ApiTokenRequests.UserPassword) =>
        api.CreateClient().PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(user.Email!, password, false), Ct);

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> read)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider);
    }

    private Task<bool> TokenWorksAsync(string token) => InScopeAsync(async services =>
        await services.GetRequiredService<IApiTokenAuthenticator>().AuthenticateAsync(token, Ct) is not null);

    private Task<int> CountAuditAsync(string action, Guid userId) => InScopeAsync(services =>
        services.GetRequiredService<AppDbContext>().Set<AuditEvent>().CountAsync(e => e.Action == action && e.TargetKey == userId.ToString(), Ct));

    private static async Task<UserResponse?> FindAsync(HttpClient admin, Guid userId) =>
        (await ApiAssert.Success<List<UserResponse>>(await admin.GetAsync(Route, Ct))).SingleOrDefault(u => u.Id == userId);

    [Fact]
    public async Task Lock_RefusesSessionTokenAndSignIn_UntilUnlocked()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.User);
        var token = (await ApiTokenRequests.CreateAsync(client, ApiTokenRequests.Request(allWorkspaces: true))).Value;
        Assert.Null((await FindAsync(ws.Client, user.Id))!.LockedAt);
        Assert.True(await TokenWorksAsync(token));

        NoContent(await LockAsync(ws.Client, user.Id));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Me, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(TestWorkspace.Route, Ct)).StatusCode);
        Assert.False(await TokenWorksAsync(token));
        await ApiAssert.Error(await LoginAsync(user), HttpStatusCode.Forbidden, AuthErrors.Codes.AccountLocked);
        // A wrong password learns nothing about the lock.
        await ApiAssert.Error(await LoginAsync(user, WrongPassword), HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);
        Assert.NotNull((await FindAsync(ws.Client, user.Id))!.LockedAt);

        NoContent(await UnlockAsync(ws.Client, user.Id));

        await ApiAssert.Success<CurrentUserResponse>(await LoginAsync(user));
        Assert.True(await TokenWorksAsync(token));
        var unlocked = (await FindAsync(ws.Client, user.Id))!;
        Assert.Null(unlocked.LockedAt);
        Assert.Equal(WorkspaceRoles.User, Assert.Single(unlocked.Workspaces).Role);
    }

    [Fact]
    public async Task LockAndUnlock_Twice_AuditOnce()
    {
        var admin = await api.CreateSignedInClientAsync();
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);

        NoContent(await UnlockAsync(admin, user.Id));
        Assert.Equal(0, await CountAuditAsync(AuditActions.UserUnlock, user.Id));
        for (var i = 0; i < 2; i++) NoContent(await LockAsync(admin, user.Id));
        for (var i = 0; i < 2; i++) NoContent(await UnlockAsync(admin, user.Id));

        Assert.Equal(1, await CountAuditAsync(AuditActions.UserLock, user.Id));
        Assert.Equal(1, await CountAuditAsync(AuditActions.UserUnlock, user.Id));
    }

    /// <summary>Identity saves every column: one that read the user before the lock must not write it away.</summary>
    [Fact]
    public async Task Lock_IsNotUndone_ByASaveThatReadTheUserBefore()
    {
        var admin = await api.CreateSignedInClientAsync();
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await using var scope = api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var read = (await users.FindByIdAsync(user.Id.ToString()))!;

        NoContent(await LockAsync(admin, user.Id));

        Assert.False((await users.AccessFailedAsync(read)).Succeeded);
        Assert.NotNull((await FindAsync(admin, user.Id))!.LockedAt);
    }

    [Fact]
    public async Task Delete_EndsTheSession_RemovesRolesAndTokens_KeepsHistory()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);
        var token = (await ApiTokenRequests.CreateAsync(client, ApiTokenRequests.Request(allWorkspaces: true))).Value;

        NoContent(await DeleteAsync(ws.Client, user.Id));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Me, Ct)).StatusCode);
        Assert.False(await TokenWorksAsync(token));
        await ApiAssert.Error(await LoginAsync(user), HttpStatusCode.Unauthorized, AuthErrors.Codes.InvalidCredentials);
        Assert.Null(await FindAsync(ws.Client, user.Id));
        Assert.False(await InScopeAsync(s => s.GetRequiredService<AppDbContext>().Set<WorkspaceMember>().AnyAsync(m => m.UserId == user.Id, Ct)));
        Assert.False(await InScopeAsync(s => s.GetRequiredService<AppDbContext>().Set<ApiToken>().AnyAsync(t => t.UserId == user.Id, Ct)));
        Assert.Equal(1, await CountAuditAsync(AuditActions.UserDelete, user.Id));
        Assert.True(await InScopeAsync(s => s.GetRequiredService<AppDbContext>().Set<AuditEvent>()
            .AnyAsync(e => e.Action == AuditActions.ApiTokenCreate && e.ActorUserId == user.Id && e.ActorName == user.Email, Ct)));

        // The email is free again, and its new user starts without the old roles.
        var again = await ApiAssert.Success<UserResponse>(await ws.Client.PostAsJsonAsync(Route,
            new CreateUserRequest(user.Email!, ApiTokenRequests.UserPassword, false, [new(ws.Id, WorkspaceRoles.User)]), Ct));
        Assert.NotEqual(user.Id, again.Id);
        Assert.Equal(WorkspaceRoles.User, Assert.Single(again.Workspaces).Role);
    }

    [Fact]
    public async Task Delete_SystemAdmin_TakesTheRoleWithIt()
    {
        var admin = await api.CreateSignedInClientAsync();
        var created = await ApiAssert.Success<UserResponse>(await admin.PostAsJsonAsync(Route,
            new CreateUserRequest($"{Guid.NewGuid():N}@timeops.test", ApiTokenRequests.UserPassword, true, []), Ct));

        NoContent(await DeleteAsync(admin, created.Id));

        Assert.False(await InScopeAsync(s => s.GetRequiredService<IUserRepository>().HasRoleAsync(created.Id, Roles.SystemAdmin, Ct)));
    }

    [Fact]
    public async Task OwnOrUnknownUser_IsRefused_AndOnlySystemAdminsMayCall()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var me = await ApiAssert.Success<CurrentUserResponse>(await ws.Client.GetAsync(Me, Ct));
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);

        await ApiAssert.Error(await LockAsync(ws.Client, me.Id), HttpStatusCode.Conflict, UserErrors.Codes.OwnAccount);
        await ApiAssert.Error(await DeleteAsync(ws.Client, me.Id), HttpStatusCode.Conflict, UserErrors.Codes.OwnAccount);
        foreach (var call in new[] { LockAsync, UnlockAsync, DeleteAsync })
        {
            await ApiAssert.Error(await call(ws.Client, Guid.NewGuid()), HttpStatusCode.NotFound, UserErrors.Codes.NotFound);
            Assert.Equal(HttpStatusCode.Forbidden, (await call(client, me.Id)).StatusCode);
        }
    }

    /// <summary>A WebSocket stays open after the lock, so the hub methods check the user themselves.</summary>
    [Fact]
    public async Task Lock_RefusesHubCalls_OnAnOpenWebSocket()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.User);
        var cookie = (await LoginAsync(user)).Headers.GetValues(HeaderNames.SetCookie).Single().Split(';')[0];
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, RunsHub.Route.TrimStart('/')), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.WebSocketFactory = async (context, token) =>
                {
                    var sockets = api.Server.CreateWebSocketClient();
                    sockets.ConfigureRequest = request => request.Headers.Cookie = cookie;
                    return await sockets.ConnectAsync(context.Uri, token);
                };
            })
            .Build();
        await hub.StartAsync(Ct);
        Task SubscribeAsync() => hub.InvokeAsync(nameof(RunsHub.Subscribe), ws.Id, Guid.NewGuid(), 0L, Ct);
        var before = await Assert.ThrowsAsync<HubException>(SubscribeAsync); // allowed in; there is no such run
        Assert.DoesNotContain(AuthErrors.Codes.SessionExpired, before.Message);

        NoContent(await LockAsync(ws.Client, user.Id));

        Assert.Contains(AuthErrors.Codes.SessionExpired, (await Assert.ThrowsAsync<HubException>(SubscribeAsync)).Message);
    }
}
