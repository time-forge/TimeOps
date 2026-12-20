using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Features.Terminal;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Users;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;

/// <summary>Terminal and live logs follow the same rules as the endpoints.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class HubAccessTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<HubConnection> ConnectAsync(TimeOpsApiFactory factory, string route, string cookie)
    {
        var hub = new HubConnectionBuilder().WithUrl(new Uri(factory.Server.BaseAddress, route.TrimStart('/')), options =>
        {
            options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            options.Transports = HttpTransportType.LongPolling;
            options.Headers["Cookie"] = cookie;
        }).Build();
        await hub.StartAsync(Ct);
        return hub;
    }

    [Fact]
    public async Task Terminal_NeedsThePermission_AndARoleInTheWorkspace()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        var other = await TestWorkspace.CreateAsync(api);
        var outsider = await TestMember.CreateAsync(api, other, WorkspaceRoles.Admin);
        var user = await TestMember.CreateAsync(api, ws, WorkspaceRoles.User);
        var admin = await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin);

        await using var refused = await TerminalHubClient.ConnectAsync(api, user.Cookie);
        await using var foreign = await TerminalHubClient.ConnectAsync(api, outsider.Cookie);
        foreach (var (client, code) in new[] { (refused, WorkspaceErrors.Codes.PermissionRequired), (foreign, WorkspaceErrors.Codes.NotFound) })
        {
            Assert.Equal(code, (await client.OpenAsync(ws, server.Id)).ErrorCode);
            Assert.Equal(code, (await client.OpenPodAsync(ws, Guid.NewGuid(), "default", "web")).ErrorCode);
            Assert.Equal(code, (await client.OpenDockerContainerAsync(ws, Guid.NewGuid(), "web")).ErrorCode);
        }
        await using var allowed = await TerminalHubClient.ConnectAsync(api, admin.Cookie);
        Assert.Null((await allowed.OpenAsync(ws, server.Id)).ErrorCode);
    }

    [Fact]
    public async Task ChangedRoles_CloseTheUsersOpenTerminals()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        var admin = await TestMember.CreateAsync(api, ws, WorkspaceRoles.Admin);
        await using var client = await TerminalHubClient.ConnectAsync(api, admin.Cookie);
        var id = (await client.OpenAsync(ws, server.Id)).SessionId!.Value;
        await client.WaitForOutputAsync(id, FakeTerminal.Prompt);

        await ApiAssert.Success<UserResponse>(await ws.Client.PutAsJsonAsync($"{ApiRoutes.Prefix}{UserEndpoints.Group}/{admin.UserId}/roles",
            new UpdateUserRolesRequest(false, [new UserWorkspaceRoleRequest(ws.Id, WorkspaceRoles.User)]), TestJson.Options, Ct));

        await client.Closed(id).Task.WaitAsync(WaitLimit, Ct);
        Assert.Equal(WorkspaceErrors.Codes.PermissionRequired, (await client.OpenAsync(ws, server.Id)).ErrorCode);
    }

    [Fact]
    public async Task LiveLogs_AreForMembersOfTheWorkspace()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var outsider = await TestMember.CreateAsync(api, other, WorkspaceRoles.Admin);
        var user = await TestMember.CreateAsync(api, ws, WorkspaceRoles.User);
        var server = await CreateAsync(ws, Create(NewHost()));
        var hello = TimeOps.Provisioning.Profiles.ProfileCatalog.LoadBuiltIns().FindYaml("hello")!;
        var run = await ApiAssert.Success<RunResponse>(await ws.Client.PostAsJsonAsync(ws.Url($"/servers/{server.Id}/runs"),
            new StartRunRequest(hello, null, false, null, "hello"), TestJson.Options, Ct));

        await using var foreign = await ConnectAsync(api, RunsHub.Route, outsider.Cookie);
        foreach (var method in new[] { nameof(RunsHub.Subscribe), nameof(RunsHub.SubscribeApp), nameof(RunsHub.SubscribeDocker) })
            Assert.Contains(WorkspaceErrors.Codes.NotFound,
                (await Assert.ThrowsAsync<HubException>(() => foreign.InvokeAsync<List<RunLogLine>>(method, ws.Id, run.Id, 0L, Ct))).Message, StringComparison.Ordinal);
        await using var builds = await ConnectAsync(api, BuildsHub.Route, outsider.Cookie);
        Assert.Contains(WorkspaceErrors.Codes.NotFound, (await Assert.ThrowsAsync<HubException>(() =>
            builds.InvokeAsync<List<RunLogLine>>(nameof(BuildsHub.Subscribe), ws.Id, run.Id, 0L, Ct))).Message, StringComparison.Ordinal);
        await using var pipelines = await ConnectAsync(api, PipelinesHub.Route, outsider.Cookie);
        Assert.Contains(WorkspaceErrors.Codes.NotFound, (await Assert.ThrowsAsync<HubException>(() =>
            pipelines.InvokeAsync<object>(nameof(PipelinesHub.Subscribe), ws.Id, run.Id, Ct))).Message, StringComparison.Ordinal);

        await using var member = await ConnectAsync(api, RunsHub.Route, user.Cookie);
        await member.InvokeAsync<List<RunLogLine>>(nameof(RunsHub.Subscribe), ws.Id, run.Id, 0L, Ct);
    }

    /// <summary>The filter finds the workspace by parameter name: a method with another first id would go unchecked.</summary>
    [Fact]
    public void HubMethods_WithoutAWorkspace_AreTheKnownOnes()
    {
        var methods = typeof(TerminalHub).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(Hub)))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetBaseDefinition() == m).ToList();

        Assert.Equal(new[] { nameof(BuildsHub.Unsubscribe), nameof(PipelinesHub.Unsubscribe), nameof(RunsHub.Unsubscribe), nameof(TerminalHub.Close), nameof(TerminalHub.Input), nameof(TerminalHub.Resize) }.Order(),
            methods.Where(m => m.GetParameters().All(p => p.Name != WorkspaceAuthorization.WorkspaceParameter)).Select(m => m.Name).Order());
        Assert.All(methods.Where(m => m.DeclaringType == typeof(TerminalHub) && m.Name.StartsWith("Open", StringComparison.Ordinal)),
            m => Assert.Equal(Permissions.Terminal.Use, Assert.Single(m.GetCustomAttributes<PermissionAttribute>()).Permission));
    }
}
