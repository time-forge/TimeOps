using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.Client;
using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Features.Terminal;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.FeatureTests.McpTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Mcp;
using TimeOps.Mcp.Tools;
using TimeOps.Security.TwoFactor;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Authentication;

/// <summary>
/// docs/security.md SEC-22: two-factor authentication required for system admins or everyone. Installation-wide, so each test
/// has its own factory.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class TwoFactorRequirementTests
{
    private const string Route = ApiRoutes.Prefix + TwoFactorRequirementEndpoints.Group;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, TwoFactorRequirement requiredFor, Guid? token = null) =>
        client.PutAsJsonAsync(Route, new UpdateTwoFactorRequirementRequest(requiredFor, token), TestJson.Options, Ct);

    private static async Task<TwoFactorRequirementResponse> RequireAsync(HttpClient admin, TwoFactorRequirement requiredFor) =>
        await ApiAssert.Success<TwoFactorRequirementResponse>(await PutAsync(admin, requiredFor));

    private static async Task<IReadOnlyList<string>> EnableAsync(HttpClient client, string password)
    {
        var setup = await ApiAssert.Success<TwoFactorSetupResponse>(
            await client.PostAsJsonAsync(AuthRoutes.TwoFactorSetup, new ConfirmTwoFactorRequest(password), Ct));
        var code = Totp.Compute(setup.Key, Totp.StepAt(DateTime.UtcNow));
        return (await ApiAssert.Success<RecoveryCodesResponse>(
            await client.PostAsJsonAsync(AuthRoutes.TwoFactorEnable, new EnableTwoFactorRequest(code), Ct))).RecoveryCodes;
    }

    /// <summary>The first system admin, with two-factor on.</summary>
    private static async Task<(HttpClient Client, IReadOnlyList<string> Codes)> AdminAsync(TimeOpsApiFactory api)
    {
        var client = await api.CreateSignedInClientAsync();
        return (client, await EnableAsync(client, TimeOpsApiFactory.AdminPassword));
    }

    private static Task SetupRequired(HttpResponseMessage response) =>
        ApiAssert.Error(response, HttpStatusCode.Forbidden, AuthErrors.Codes.TwoFactorSetupRequired);

    private static async Task<bool> MustSetUpAsync(HttpClient client) =>
        (await ApiAssert.Success<CurrentUserResponse>(await client.GetAsync(AuthRoutes.Me, Ct))).TwoFactorSetupRequired;

    private static async Task<T> InScopeAsync<T>(TimeOpsApiFactory api, Func<IServiceProvider, Task<T>> run)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await run(scope.ServiceProvider);
    }

    [Fact]
    public async Task Everyone_AUserWithoutIt_ReachesOnlyTheSetup_UntilItIsDone()
    {
        await using var api = new TimeOpsApiFactory();
        var (admin, _) = await AdminAsync(api);
        var (_, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        Assert.False(await MustSetUpAsync(client));

        await RequireAsync(admin, TwoFactorRequirement.Everyone);

        Assert.True(await MustSetUpAsync(client));
        await SetupRequired(await client.GetAsync(TestWorkspace.Route, Ct));
        await SetupRequired(await client.GetAsync(ApiTokenRequests.Mine, Ct));
        await SetupRequired(await client.PostAsJsonAsync(ApiTokenRequests.Mine, ApiTokenRequests.Request(allWorkspaces: true), TestJson.Options, Ct));
        await SetupRequired(await client.PostAsync($"{RunsHub.Route}/negotiate?negotiateVersion=1", null, Ct));
        await ApiAssert.Success<List<object>>(await admin.GetAsync(TestWorkspace.Route, Ct));

        await EnableAsync(client, ApiTokenRequests.UserPassword);

        Assert.False(await MustSetUpAsync(client));
        await ApiAssert.Success<List<object>>(await client.GetAsync(TestWorkspace.Route, Ct));
    }

    [Fact]
    public async Task SignIn_SaysThatTheSetupIsMissing()
    {
        await using var api = new TimeOpsApiFactory();
        var (admin, _) = await AdminAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await RequireAsync(admin, TwoFactorRequirement.Everyone);

        var signedIn = await ApiAssert.Success<CurrentUserResponse>(await api.CreateClient().PostAsJsonAsync(
            AuthRoutes.Login, new LoginRequest(user.Email!, ApiTokenRequests.UserPassword, false), Ct));

        Assert.True(signedIn.TwoFactorSetupRequired);
    }

    [Fact]
    public async Task SystemAdmins_LeavesOtherUsersAlone_AndCountsForWhoBecomesOne()
    {
        await using var api = new TimeOpsApiFactory();
        var (admin, _) = await AdminAsync(api);
        var (user, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);

        await RequireAsync(admin, TwoFactorRequirement.SystemAdmins);
        Assert.False(await MustSetUpAsync(client));
        await ApiAssert.Success<List<object>>(await client.GetAsync(TestWorkspace.Route, Ct));

        (await admin.PutAsJsonAsync($"{ApiRoutes.Prefix}{UserEndpoints.Group}/{user.Id}/roles",
            new Contracts.Users.UpdateUserRolesRequest(true, []), Ct)).EnsureSuccessStatusCode();

        Assert.True(await MustSetUpAsync(client));
        await SetupRequired(await client.GetAsync(Route, Ct));
    }

    /// <summary>An endpoint opened by mistake would be a way around: adding one here is a decision.</summary>
    [Fact]
    public async Task OnlyTheAccountEndpoints_AreOpenWithoutTwoFactor()
    {
        await using var api = new TimeOpsApiFactory();
        await api.CreateSignedInClientAsync();

        var open = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<AllowWithoutTwoFactorAttribute>() is not null && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/')).Distinct().Order(StringComparer.Ordinal);

        Assert.Equal(new[]
        {
            AuthRoutes.Me, AuthRoutes.Password, AuthRoutes.TwoFactor, AuthRoutes.TwoFactorDisable, AuthRoutes.TwoFactorEnable,
            AuthRoutes.TwoFactorRecoveryCodes, AuthRoutes.TwoFactorSetup,
        }.Order(StringComparer.Ordinal), open);
    }

    [Fact]
    public async Task Required_CannotBeTurnedOff_AndTheRefusalUsesNoCode()
    {
        await using var api = new TimeOpsApiFactory();
        var (admin, codes) = await AdminAsync(api);
        await RequireAsync(admin, TwoFactorRequirement.SystemAdmins);
        var request = new ConfirmTwoFactorRequest(TimeOpsApiFactory.AdminPassword, RecoveryCode: codes[0]);

        await ApiAssert.Error(await admin.PostAsJsonAsync(AuthRoutes.TwoFactorDisable, request, Ct),
            HttpStatusCode.Conflict, AuthErrors.Codes.TwoFactorMandatory);
        var status = await ApiAssert.Success<TwoFactorStatusResponse>(await admin.GetAsync(AuthRoutes.TwoFactor, Ct));
        Assert.True(status is { Enabled: true, Required: true });
        Assert.Equal(RecoveryCodes.Count, status.RecoveryCodesLeft);

        await RequireAsync(admin, TwoFactorRequirement.Nobody);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(AuthRoutes.TwoFactorDisable, request, Ct)).StatusCode);
    }

    [Fact]
    public async Task Update_NeedsTwoFactorOfTheCaller_AndASystemAdmin()
    {
        await using var api = new TimeOpsApiFactory();
        var admin = await api.CreateSignedInClientAsync();
        var (_, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);

        foreach (var requiredFor in new[] { TwoFactorRequirement.SystemAdmins, TwoFactorRequirement.Everyone })
            await ApiAssert.Error(await PutAsync(admin, requiredFor), HttpStatusCode.Conflict, AuthErrors.Codes.TwoFactorOwnFirst);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(client, TwoFactorRequirement.Nobody)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(Route, new { requiredFor = 7 }, Ct)).StatusCode);

        var current = await ApiAssert.Success<TwoFactorRequirementResponse>(await admin.GetAsync(Route, Ct));
        Assert.Equal(new TwoFactorRequirementResponse(TwoFactorRequirement.Nobody, null), current);
    }

    [Fact]
    public async Task Update_WithAnOldToken_IsAConflict_AndAChangeIsAudited()
    {
        await using var api = new TimeOpsApiFactory();
        var (admin, _) = await AdminAsync(api);
        var first = await RequireAsync(admin, TwoFactorRequirement.SystemAdmins);
        await RequireAsync(admin, TwoFactorRequirement.Everyone);

        await ApiAssert.Error(await PutAsync(admin, TwoFactorRequirement.Nobody, first.ChangeToken),
            HttpStatusCode.Conflict, CommonErrors.Codes.ConcurrencyConflict);

        Assert.Equal(2, await InScopeAsync(api, s => s.GetRequiredService<AppDbContext>().Set<AuditEvent>()
            .CountAsync(e => e.Action == AuditActions.SettingsUpdate && e.TargetKey == SettingSections.TwoFactor.Key, Ct)));
    }

    /// <summary>Damaged means everyone: a system admin with two-factor can still repair it in the UI.</summary>
    [Theory]
    [InlineData("{\"requiredFor\":\"someone\"}")]
    [InlineData("{\"requiredFor\":9}")]
    [InlineData("{\"requiredFor\":null}")]
    [InlineData("[]")]
    [InlineData("not json")]
    public async Task ADamagedSetting_NeverMeansNobody(string value)
    {
        await using var api = new TimeOpsApiFactory();
        var (admin, _) = await AdminAsync(api);
        var (_, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await RequireAsync(admin, TwoFactorRequirement.SystemAdmins);
        await InScopeAsync(api, s => s.GetRequiredService<AppDbContext>().Set<Setting>()
            .Where(x => x.Key == SettingSections.TwoFactor.Key).ExecuteUpdateAsync(x => x.SetProperty(p => p.Value, value), Ct));

        await SetupRequired(await client.GetAsync(TestWorkspace.Route, Ct));
        await RequireAsync(admin, TwoFactorRequirement.Nobody);
        await ApiAssert.Success<List<object>>(await client.GetAsync(TestWorkspace.Route, Ct));
    }

    [Fact]
    public async Task AccessTokens_AreNotAffected()
    {
        // MCP is off by default (Mcp:Enabled); it must not depend on a developer's own appsettings.json.
        await using var api = new McpTests.ConfiguredMcpApiFactory();
        var (admin, _) = await AdminAsync(api);
        var (_, client) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        var token = (await ApiTokenRequests.CreateAsync(client, ApiTokenRequests.Request(allWorkspaces: true))).Value;

        await RequireAsync(admin, TwoFactorRequirement.Everyone);

        await ApiAssert.Error(await client.GetAsync(TestWorkspace.Route, Ct), HttpStatusCode.Forbidden, AuthErrors.Codes.TwoFactorSetupRequired);
        var http = api.CreateClient();
        await using var mcp = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, McpSetup.Route),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { [HeaderNames.Authorization] = $"Bearer {token}" },
        }, http, loggerFactory: null, ownsHttpClient: true), cancellationToken: Ct);
        Assert.NotEqual(true, (await mcp.CallToolAsync(WorkspaceTools.ListWorkspacesName, cancellationToken: Ct)).IsError);
    }

    /// <summary>Records whose terminals are closed; nothing else of the service is called here.</summary>
    public class TerminalSpy : DispatchProxy
    {
        public List<Guid> ClosedFor { get; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(ITerminalService.CloseAllForUserAsync)) throw new NotSupportedException(method?.Name);
            ClosedFor.Add((Guid)args![0]!);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Update_ClosesTheTerminals_OfThoseWhoMustSetItUpFirst()
    {
        var terminals = DispatchProxy.Create<ITerminalService, TerminalSpy>();
        var closed = ((TerminalSpy)terminals).ClosedFor;
        await using var api = TimeOpsApiFactory.WithServices(s => s.Replace(ServiceDescriptor.Scoped(_ => terminals)));
        var (admin, _) = await AdminAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        closed.Clear();

        await RequireAsync(admin, TwoFactorRequirement.SystemAdmins);
        Assert.Empty(closed);
        await RequireAsync(admin, TwoFactorRequirement.Everyone);
        Assert.Equal([user.Id], closed);
    }

    /// <summary>A WebSocket stays open after the change, so the hub methods check the requirement themselves.</summary>
    [Fact]
    public async Task HubCalls_OnAnOpenWebSocket_AreRefused()
    {
        await using var api = new TimeOpsApiFactory();
        var (admin, _) = await AdminAsync(api);
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        var login = await api.CreateClient().PostAsJsonAsync(
            AuthRoutes.Login, new LoginRequest(user.Email!, ApiTokenRequests.UserPassword, false), Ct);
        var cookie = login.Headers.GetValues(HeaderNames.SetCookie).Single().Split(';')[0];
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
        async Task<string> SubscribeAsync() => (await Assert.ThrowsAsync<HubException>(
            () => hub.InvokeAsync(nameof(RunsHub.Subscribe), Guid.NewGuid(), Guid.NewGuid(), 0L, Ct))).Message;
        Assert.DoesNotContain(AuthErrors.Codes.TwoFactorSetupRequired, await SubscribeAsync()); // allowed in; no such workspace

        await RequireAsync(admin, TwoFactorRequirement.Everyone);

        Assert.Contains(AuthErrors.Codes.TwoFactorSetupRequired, await SubscribeAsync());
    }
}
