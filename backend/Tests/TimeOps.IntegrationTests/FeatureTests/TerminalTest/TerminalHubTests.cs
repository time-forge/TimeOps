using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Terminal;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.TerminalTest;

public sealed class TerminalHubTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private async Task<(TestWorkspace Ws, Guid ServerId, string Host)> ServerAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        return (ws, server.Id, host);
    }

    private async Task<(TerminalHubClient Client, Guid SessionId, FakeTerminal Fake)> OpenSessionAsync()
    {
        var (ws, serverId, _) = await ServerAsync();
        var client = await TerminalHubClient.ConnectAsync(api);
        var opened = await client.OpenAsync(ws, serverId);
        Assert.Null(opened.ErrorCode);
        var id = opened.SessionId!.Value;
        await client.WaitForOutputAsync(id, FakeTerminal.Prompt);
        return (client, id, api.Ssh.Terminals.Last());
    }

    [Fact]
    public async Task Open_ShowsPromptAndEchoesInput()
    {
        var (client, id, _) = await OpenSessionAsync();
        await using var _c = client;

        await client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "ls\r", Ct);

        await client.WaitForOutputAsync(id, "ls\r");
    }

    [Fact]
    public async Task Input_TwoQuickChunks_ArriveInOrder()
    {
        var (client, id, _) = await OpenSessionAsync();
        await using var _c = client;

        var first = client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "a", Ct);
        var second = client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "b", Ct);
        await Task.WhenAll(first, second);

        await client.WaitForOutputAsync(id, "ab");
    }

    [Fact]
    public async Task Resize_IsForwarded()
    {
        var (client, id, fake) = await OpenSessionAsync();
        await using var _c = client;

        await client.Hub.InvokeAsync(nameof(TerminalHub.Resize), id, 120, 40, Ct);

        Assert.Contains(new Provisioning.Ssh.TerminalSize(120, 40), fake.Sizes);
    }

    [Fact]
    public async Task Exit_ClosesWithReasonExited()
    {
        var (client, id, fake) = await OpenSessionAsync();
        await using var _c = client;

        await client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, FakeTerminal.ExitInput, Ct);

        Assert.Equal(TerminalCloseReasons.Exited, await client.Closed(id).Task.WaitAsync(WaitLimit, Ct));
        await fake.DisposedSignal.Task.WaitAsync(WaitLimit, Ct);
    }

    [Fact]
    public async Task Close_DisposesSession()
    {
        var (client, id, fake) = await OpenSessionAsync();
        await using var _c = client;

        await client.Hub.InvokeAsync(nameof(TerminalHub.Close), id, Ct);

        Assert.Equal(TerminalCloseReasons.Closed, await client.Closed(id).Task.WaitAsync(WaitLimit, Ct));
        Assert.True(fake.Disposed);
    }

    [Fact]
    public async Task Disconnect_DisposesSession()
    {
        var (client, _, fake) = await OpenSessionAsync();

        await client.Hub.StopAsync(Ct);
        await client.DisposeAsync();

        await fake.DisposedSignal.Task.WaitAsync(WaitLimit, Ct);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherConnection_CannotUseSession()
    {
        var (client, id, fake) = await OpenSessionAsync();
        await using var _c = client;
        await using var other = await TerminalHubClient.ConnectAsync(api);

        var error = await Assert.ThrowsAsync<HubException>(() => other.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "x", Ct));
        await Assert.ThrowsAsync<HubException>(() => other.Hub.InvokeAsync(nameof(TerminalHub.Close), id, Ct));

        Assert.Contains(TerminalErrors.Codes.SessionNotFound, error.Message, StringComparison.Ordinal);
        Assert.False(fake.Disposed);
        Assert.False(client.Closed(id).Task.IsCompleted);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Open_HostKeyChanged_ReturnsMismatch()
    {
        var (ws, serverId, host) = await ServerAsync();
        api.Ssh.RotateHostKey(host);
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenAsync(ws, serverId);

        Assert.Null(opened.SessionId);
        Assert.Equal(ServerErrors.Codes.HostKeyMismatch, opened.ErrorCode);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Open_ServerOfAnotherWorkspace_ReturnsNotFound()
    {
        var (_, serverId, _) = await ServerAsync();
        var other = await TestWorkspace.CreateAsync(api);
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenAsync(other, serverId);

        Assert.Null(opened.SessionId);
        Assert.Equal(ServerErrors.Codes.NotFound, opened.ErrorCode);
    }

    [Fact]
    public async Task Open_MoreThanPerConnectionLimit_ReturnsLimit()
    {
        var (ws, serverId, _) = await ServerAsync();
        await using var client = await TerminalHubClient.ConnectAsync(api);
        for (var i = 0; i < 4; i++) Assert.NotNull((await client.OpenAsync(ws, serverId)).SessionId);

        var fifth = await client.OpenAsync(ws, serverId);

        Assert.Equal(TerminalErrors.Codes.SessionLimit, fifth.ErrorCode);
        Assert.True(api.Ssh.Terminals.Last().Disposed);
    }

    [Fact]
    public async Task Open_InvalidSize_ReturnsValidationError()
    {
        var (ws, serverId, _) = await ServerAsync();
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenAsync(ws, serverId, columns: 0, rows: 24);

        Assert.Null(opened.SessionId);
        Assert.Equal(TerminalErrors.Codes.InvalidSize, opened.ErrorCode);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Logout_ClosesUsersSessions()
    {
        var (client, id, fake) = await OpenSessionAsync();
        await using var _c = client;
        var http = await api.CreateSignedInClientAsync();

        var response = await http.PostAsync(AuthRoutes.Logout, null, Ct);

        response.EnsureSuccessStatusCode();
        Assert.Equal(TerminalCloseReasons.SignedOut, await client.Closed(id).Task.WaitAsync(WaitLimit, Ct));
        Assert.True(fake.Disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task LockOrDeleteUser_ClosesOnlyTheirSessions(bool delete)
    {
        var (ws, serverId, _) = await ServerAsync();
        var (user, http) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, user.Id, WorkspaceRoles.Admin);
        var login = await http.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(user.Email!, ApiTokenRequests.UserPassword, false), Ct);
        var cookie = login.Headers.GetValues("Set-Cookie").Last().Split(';')[0];
        await using var theirs = await TerminalHubClient.ConnectAsync(api, cookie);
        Assert.NotNull((await theirs.OpenAsync(ws, serverId)).SessionId);
        var fake = api.Ssh.Terminals.Last();
        await using var mine = await TerminalHubClient.ConnectAsync(api);
        Assert.NotNull((await mine.OpenAsync(ws, serverId)).SessionId);
        var other = api.Ssh.Terminals.Last();

        var route = $"{ApiRoutes.Prefix}{UserEndpoints.Group}/{user.Id}";
        (delete ? await ws.Client.DeleteAsync(route, Ct) : await ws.Client.PostAsync($"{route}/lock", null, Ct)).EnsureSuccessStatusCode();

        await fake.DisposedSignal.Task.WaitAsync(WaitLimit, Ct);
        Assert.False(other.Disposed);
    }

    [Fact]
    public async Task CloseIdle_ClosesSessionsWithoutRecentInput()
    {
        var (client, id, fake) = await OpenSessionAsync();
        await using var _c = client;
        await using var scope = api.Services.CreateAsyncScope();

        var closed = await scope.ServiceProvider.GetRequiredService<ITerminalService>().CloseIdleAsync(DateTime.UtcNow.AddMinutes(31));

        Assert.True(closed >= 1);
        Assert.Equal(TerminalCloseReasons.Idle, await client.Closed(id).Task.WaitAsync(WaitLimit, Ct));
        Assert.True(fake.Disposed);
    }

    [Fact]
    public async Task CloseIdle_RecentInput_KeepsSession()
    {
        var (client, id, fake) = await OpenSessionAsync();
        await using var _c = client;
        await using var scope = api.Services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<ITerminalService>().CloseIdleAsync(DateTime.UtcNow.AddMinutes(29));

        Assert.False(fake.Disposed);
        Assert.False(client.Closed(id).Task.IsCompleted);
    }

    [Fact]
    public async Task Open_ConnectionDropsDuringHandshake_SessionIsClosed()
    {
        var (ws, serverId, host) = await ServerAsync();
        var release = new TaskCompletionSource();
        var reached = api.Ssh.HoldNextTerminalOpen(host, release.Task);
        var client = await TerminalHubClient.ConnectAsync(api);
        var opening = client.OpenAsync(ws, serverId);
        await reached.WaitAsync(WaitLimit, Ct);

        await client.Hub.StopAsync(Ct);
        await client.DisposeAsync();
        await Task.Delay(200, Ct); // let the server process the disconnect before the handshake finishes
        release.SetResult();
        await Assert.ThrowsAnyAsync<Exception>(() => opening);

        var fake = await WaitForTerminalAsync(host);
        await fake.DisposedSignal.Task.WaitAsync(WaitLimit, Ct);
    }

    [Fact]
    public async Task Input_LargePaste_IsDeliveredWithoutDroppingTheConnection()
    {
        var (client, id, _) = await OpenSessionAsync();
        await using var _c = client;
        var paste = new string('x', 100_000) + "END";

        await client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, paste, Ct);

        await client.WaitForOutputAsync(id, "END");
        Assert.Equal(Microsoft.AspNetCore.SignalR.Client.HubConnectionState.Connected, client.Hub.State);
    }

    private async Task<FakeTerminal> WaitForTerminalAsync(string host)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        var before = api.Ssh.Terminals.Count;
        while (true)
        {
            if (api.Ssh.TerminalHosts.TryGetValue(host, out var terminal)) return terminal;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"No terminal opened on {host} ({before} total).");
            await Task.Delay(20, Ct);
        }
    }
}
