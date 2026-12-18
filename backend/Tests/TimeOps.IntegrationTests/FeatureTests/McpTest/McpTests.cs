using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TimeOps.Application.Common;
using TimeOps.Contracts.ApiTokens;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Mcp;
using TimeOps.Mcp.Tools;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ApiTokenTest.ApiTokenRequests;

namespace TimeOps.IntegrationTests.FeatureTests.McpTest;

/// <summary>The MCP endpoint with personal access tokens, through the real SDK client and raw JSON-RPC.</summary>
public sealed class McpTests(McpTests.McpApiFactory api) : IClassFixture<McpTests.McpApiFactory>
{
    private const string BearerScheme = "Bearer";
    private const string EnabledSetting = McpOptions.SectionName + ":" + nameof(McpOptions.Enabled);
    private const string FailedAuthSetting = McpOptions.SectionName + ":" + nameof(McpOptions.FailedAuthPerMinute);
    private const string JsonRpcListTools = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";
    private const string JsonMediaType = "application/json";
    private const string EventStreamMediaType = "text/event-stream";
    private const string PingToolName = "ping";
    private const string UnknownToken = "tops_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<McpClient> ConnectAsync(TimeOpsApiFactory factory, string token, string scheme = BearerScheme)
    {
        var http = factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, McpSetup.Route),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { [HeaderNames.Authorization] = $"{scheme} {token}" },
        }, http, loggerFactory: null, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: Ct);
    }

    private static Task<HttpResponseMessage> PostListToolsAsync(HttpClient client, string? authorization)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, McpSetup.Route)
        {
            Content = new StringContent(JsonRpcListTools, Encoding.UTF8, JsonMediaType),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonMediaType));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(EventStreamMediaType));
        if (authorization is not null) request.Headers.TryAddWithoutValidation(HeaderNames.Authorization, authorization);
        return client.SendAsync(request, Ct);
    }

    private static async Task<string> TokenAsync(TimeOpsApiFactory factory, CreateApiTokenRequest? request = null) =>
        (await CreateAsync(await factory.CreateSignedInClientAsync(), request ?? Request(allWorkspaces: true))).Value;

    private static async Task<IReadOnlyList<Guid>> ListWorkspaceIdsAsync(McpClient client)
    {
        var result = await client.CallToolAsync(WorkspaceTools.ListWorkspacesName, cancellationToken: Ct);
        Assert.NotEqual(true, result.IsError);
        var json = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(json).RootElement.EnumerateArray().Select(w => w.GetProperty("id").GetGuid()).ToList();
    }

    [Fact]
    public async Task ListTools_WithToken_ReturnsTools()
    {
        await using var client = await ConnectAsync(api, await TokenAsync(api));

        var names = (await client.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name).ToList();

        Assert.Contains(ServerTools.ServerInfoName, names);
        Assert.Contains(WorkspaceTools.ListWorkspacesName, names);
        Assert.DoesNotContain(PingToolName, names); // the protocol has its own ping; a tool would only add noise
    }

    [Fact]
    public async Task Connect_ReturnsServerInstructions()
    {
        await using var client = await ConnectAsync(api, await TokenAsync(api));

        Assert.Equal(McpSetup.ServerInstructions, client.ServerInstructions);
        Assert.Contains("deploy", client.ServerInstructions);
        foreach (var tool in new[] { ApplicationTools.ListApplicationsName, ApplicationTools.GetApplicationStatusName, ApplicationPodTools.ListApplicationPodsName,
                     ApplicationPodTools.GetApplicationPodLogsName, WorkspaceTools.ListWorkspacesName,
                     ClusterTools.ListClustersName, ClusterTools.ListClusterResourcesName, ClusterTools.GetClusterResourceName,
                     ClusterTools.ListClusterEventsName, ClusterTools.GetClusterPodLogsName })
            Assert.Contains(tool, client.ServerInstructions);
    }

    [Fact]
    public async Task CallServerInfo_WithToken_ReturnsServerName()
    {
        await using var client = await ConnectAsync(api, await TokenAsync(api));

        var result = await client.CallToolAsync(ServerTools.ServerInfoName, cancellationToken: Ct);

        Assert.NotEqual(true, result.IsError);
        Assert.Contains(McpSetup.ServerName, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ListWorkspaces_SelectedToken_ReturnsOnlySelected()
    {
        var selected = await TestWorkspace.CreateAsync(api);
        await TestWorkspace.CreateAsync(api);
        await using var client = await ConnectAsync(api, await TokenAsync(api, Request(workspaceIds: [selected.Id])));

        Assert.Equal([selected.Id], await ListWorkspaceIdsAsync(client));
    }

    [Fact]
    public async Task ListWorkspaces_AllToken_ReturnsEvery()
    {
        var ws1 = await TestWorkspace.CreateAsync(api);
        var ws2 = await TestWorkspace.CreateAsync(api);
        await using var client = await ConnectAsync(api, await TokenAsync(api));

        var ids = await ListWorkspaceIdsAsync(client);

        Assert.Contains(ws1.Id, ids);
        Assert.Contains(ws2.Id, ids);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ListWorkspaces_WithoutReadScope_ReturnsToolError()
    {
        await using var client = await ConnectAsync(api, await TokenAsync(api, Request(allWorkspaces: true, scopes: [ApiTokenScopes.McpLogs])));

        var result = await client.CallToolAsync(WorkspaceTools.ListWorkspacesName, cancellationToken: Ct);

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task Mcp_TokenWithSpacesAndLowercaseScheme_Authenticates()
    {
        var token = await TokenAsync(api);

        var response = await PostListToolsAsync(api.CreateClient(), $"bearer   {token}   ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Call_SetsLastUsedAt()
    {
        var admin = await api.CreateSignedInClientAsync();
        var created = await CreateAsync(admin, Request(allWorkspaces: true));

        await PostListToolsAsync(api.CreateClient(), $"{BearerScheme} {created.Value}");

        Assert.NotNull((await ListMineAsync(admin)).Single(t => t.Id == created.Token.Id).LastUsedAt);
    }

    public static TheoryData<string> RefusedCases() => ["none", "unknown", "malformed", "revoked", "cookie only"];

    [Theory]
    [MemberData(nameof(RefusedCases))]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Post_WithoutValidToken_ReturnsUnauthorized(string refused)
    {
        var admin = await api.CreateSignedInClientAsync();
        var revoked = await CreateAsync(admin, Request(allWorkspaces: true));
        await admin.DeleteAsync($"{Mine}/{revoked.Token.Id}", Ct);
        var (client, authorization) = refused switch
        {
            "none" => (api.CreateClient(), (string?)null),
            "unknown" => (api.CreateClient(), $"{BearerScheme} {UnknownToken}"),
            "malformed" => (api.CreateClient(), $"{BearerScheme} not-a-token"),
            "revoked" => (api.CreateClient(), $"{BearerScheme} {revoked.Value}"),
            "cookie only" => (admin, null),
            _ => throw new ArgumentOutOfRangeException(nameof(refused)),
        };

        var response = await PostListToolsAsync(client, authorization);

        await ApiAssert.Error(response, HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);
        Assert.Contains(BearerScheme, response.Headers.WwwAuthenticate.ToString());
    }

    /// <summary>
    /// Failed-login lockout (anyone who knows the email can trigger it) must not switch off the user's MCP clients:
    /// a token is a separate credential.
    /// </summary>
    [Fact]
    public async Task Post_UserLockedOutByFailedLogins_StillAuthenticates()
    {
        var (user, client) = await CreateSignedInUserAsync(api);
        var created = await CreateAsync(client, Request(allWorkspaces: true));
        using (var scope = api.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var stored = (await users.FindByIdAsync(user.Id.ToString()))!;
            await users.SetLockoutEnabledAsync(stored, true);
            await users.SetLockoutEndDateAsync(stored, DateTimeOffset.UtcNow.AddHours(1));
        }

        Assert.Equal(HttpStatusCode.OK, (await PostListToolsAsync(api.CreateClient(), $"{BearerScheme} {created.Value}")).StatusCode);
    }

    /// <summary>"All workspaces" means all of the user's, as they are at the time of the call.</summary>
    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task AllWorkspacesToken_SeesOnlyWorkspacesWithARole()
    {
        var mine = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var (user, client) = await CreateSignedInUserAsync(api);
        var member = await mine.AddMemberAsync(api, user.Id, WorkspaceRoles.User);
        await using var mcp = await ConnectAsync(api, (await CreateAsync(client, Request(allWorkspaces: true))).Value);

        Assert.Equal([mine.Id], await ListWorkspaceIdsAsync(mcp));
        var foreign = await mcp.CallToolAsync(ApplicationTools.ListApplicationsName,
            new Dictionary<string, object?> { ["workspace"] = other.Workspace.Slug }, cancellationToken: Ct);
        Assert.True(foreign.IsError);

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
            db.Remove((await db.FindAsync<WorkspaceMember>([member.Id], Ct))!);
            await db.SaveChangesAsync(Ct);
        }
        Assert.Empty(await ListWorkspaceIdsAsync(mcp));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Post_ExpiredToken_ReturnsUnauthorized()
    {
        var time = new FakeTime(DateTime.UtcNow);
        await using var own = new ConfiguredMcpApiFactory(time);
        var token = await TokenAsync(own, Request(allWorkspaces: true, expiresInDays: 7));
        Assert.Equal(HttpStatusCode.OK, (await PostListToolsAsync(own.CreateClient(), $"{BearerScheme} {token}")).StatusCode);

        time.Advance(TimeSpan.FromDays(8));

        Assert.Equal(HttpStatusCode.Unauthorized, (await PostListToolsAsync(own.CreateClient(), $"{BearerScheme} {token}")).StatusCode);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task FailedAttempts_OverLimit_Return429_UntilTheWindowEnds()
    {
        var time = new FakeTime(DateTime.UtcNow);
        await using var own = new ConfiguredMcpApiFactory(time, failedAuthPerMinute: 3);
        var token = await TokenAsync(own);
        var bad = $"{BearerScheme} {UnknownToken}";

        Assert.Equal(HttpStatusCode.OK, (await PostListToolsAsync(own.CreateClient(), $"{BearerScheme} {token}")).StatusCode);
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await PostListToolsAsync(own.CreateClient(), bad)).StatusCode);
        var blocked = await PostListToolsAsync(own.CreateClient(), bad);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.NotNull(blocked.Headers.RetryAfter);

        time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await PostListToolsAsync(own.CreateClient(), bad)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostListToolsAsync(own.CreateClient(), $"{BearerScheme} {token}")).StatusCode);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task FailedAttempts_FromOneIpv6Network_CountAsOneClient_OtherNetworksKeepTheirOwn()
    {
        await using var own = new ConfiguredMcpApiFactory(failedAuthPerMinute: 3);
        var bad = $"{BearerScheme} {UnknownToken}";

        // One customer holds a whole /64: a new address for each guess must not start a new count.
        for (var i = 1; i <= 3; i++)
        {
            using var guess = From(own, $"2001:db8:1:2::{i}");
            Assert.Equal(HttpStatusCode.Unauthorized, (await PostListToolsAsync(guess, bad)).StatusCode);
        }
        using var sameNetwork = From(own, "2001:db8:1:2:ffff:ffff:ffff:ffff");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostListToolsAsync(sameNetwork, bad)).StatusCode);

        using var otherNetwork = From(own, "2001:db8:1:3::1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostListToolsAsync(otherNetwork, bad)).StatusCode);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task FailedAttempts_Ipv4AndItsMappedIpv6Spelling_CountAsOneClient()
    {
        await using var own = new ConfiguredMcpApiFactory(failedAuthPerMinute: 3);
        var bad = $"{BearerScheme} {UnknownToken}";

        // A dual-stack socket reports an IPv4 client as ::ffff:a.b.c.d: both spellings are the same client.
        for (var i = 0; i < 3; i++)
        {
            using var guess = From(own, i % 2 == 0 ? "203.0.113.7" : "::ffff:203.0.113.7");
            Assert.Equal(HttpStatusCode.Unauthorized, (await PostListToolsAsync(guess, bad)).StatusCode);
        }
        using var otherSpelling = From(own, "::ffff:203.0.113.7");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostListToolsAsync(otherSpelling, bad)).StatusCode);
    }

    /// <summary>A client whose requests come from <paramref name="address"/>.</summary>
    private static HttpClient From(TimeOpsApiFactory factory, string address) =>
        new(factory.Server.CreateHandler(context => context.Connection.RemoteIpAddress = IPAddress.Parse(address)))
        {
            BaseAddress = factory.Server.BaseAddress,
        };

    [Fact]
    public async Task Post_WhenDisabled_ReturnsNotFound()
    {
        // Signed in: anonymous requests to unknown paths get 401 from the fallback policy before routing says 404.
        await using var disabled = new ConfiguredMcpApiFactory(enabled: false);

        var response = await PostListToolsAsync(await disabled.CreateSignedInClientAsync(), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Start_InvalidFailedAuthPerMinute_Fails()
    {
        await using var invalid = new ConfiguredMcpApiFactory(failedAuthPerMinute: 0, startsOnly: true);

        var error = Assert.ThrowsAny<Exception>(() => invalid.CreateClient());

        Assert.Contains(McpOptions.InvalidMessage, error.ToString());
    }

    /// <summary>The shared fixture: MCP on, real clock.</summary>
    public sealed class McpApiFactory : ConfiguredMcpApiFactory;

    /// <summary>The Api with MCP set explicitly (the committed appsettings.json may enable it), optionally a fake clock.</summary>
    public class ConfiguredMcpApiFactory : TimeOpsApiFactory
    {
        private readonly bool _enabled;
        private readonly int? _failedAuthPerMinute;
        private readonly FakeTime? _time;
        private readonly bool _startsOnly;

        public ConfiguredMcpApiFactory(FakeTime? time = null, bool enabled = true, int? failedAuthPerMinute = null, bool startsOnly = false)
        {
            _time = time;
            _enabled = enabled;
            _failedAuthPerMinute = failedAuthPerMinute;
            _startsOnly = startsOnly;
        }

        protected override bool DropsDatabaseOnDispose => !_startsOnly;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(EnabledSetting, _enabled.ToString());
            if (_failedAuthPerMinute is { } limit) builder.UseSetting(FailedAuthSetting, limit.ToString());
        }

        protected override void ConfigureTestServices(IServiceCollection services)
        {
            if (_time is not null) services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_time));
        }
    }
}
