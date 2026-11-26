using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TimeOps.Application.Common;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Mcp;
using TimeOps.Mcp.Tools;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.McpTest;

/// <summary>The MCP endpoint through the real SDK client: key check, tool list, tool calls.</summary>
public sealed class McpTests(McpTests.McpApiFactory api) : IClassFixture<McpTests.McpApiFactory>
{
    private const string TestApiKey = "timeops-test-mcp-key-0123456789abcdef";
    private const string BearerScheme = "Bearer";
    private const string EnabledSetting = McpOptions.SectionName + ":" + nameof(McpOptions.Enabled);
    private const string ApiKeySetting = McpOptions.SectionName + ":" + nameof(McpOptions.ApiKey);
    private const string JsonRpcListTools = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";
    private const string JsonMediaType = "application/json";
    private const string EventStreamMediaType = "text/event-stream";
    private const string PingMessage = "hello from the test";
    private const string MessageArgument = "message";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListTools_WithKey_ReturnsSampleTools()
    {
        await using var client = await ConnectAsync(TestApiKey);

        var tools = await client.ListToolsAsync(cancellationToken: Ct);

        Assert.Contains(tools, t => t.Name == ServerTools.ServerInfoName);
        Assert.Contains(tools, t => t.Name == ServerTools.PingName);
    }

    [Fact]
    public async Task CallPing_WithKey_ReturnsMessage()
    {
        await using var client = await ConnectAsync(TestApiKey);

        var result = await client.CallToolAsync(
            ServerTools.PingName, new Dictionary<string, object?> { [MessageArgument] = PingMessage }, cancellationToken: Ct);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(PingMessage, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task CallServerInfo_WithKey_ReturnsServerName()
    {
        await using var client = await ConnectAsync(TestApiKey);

        var result = await client.CallToolAsync(ServerTools.ServerInfoName, cancellationToken: Ct);

        Assert.NotEqual(true, result.IsError);
        Assert.Contains(McpSetup.ServerName, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task Post_WithoutKey_ReturnsUnauthorized() =>
        await ApiAssert.Error(await PostListToolsAsync(api.CreateClient(), apiKey: null), HttpStatusCode.Unauthorized,
            CommonErrors.Codes.Unauthorized);

    [Fact]
    public async Task Post_WithWrongKey_ReturnsUnauthorized() =>
        await ApiAssert.Error(await PostListToolsAsync(api.CreateClient(), TestApiKey + "x"), HttpStatusCode.Unauthorized,
            CommonErrors.Codes.Unauthorized);

    [Fact]
    public async Task Post_WithSessionCookieOnly_ReturnsUnauthorized() =>
        await ApiAssert.Error(await PostListToolsAsync(await api.CreateSignedInClientAsync(), apiKey: null),
            HttpStatusCode.Unauthorized, CommonErrors.Codes.Unauthorized);

    [Fact]
    public async Task Post_WhenDisabled_ReturnsNotFound()
    {
        // Signed in: anonymous requests to unknown paths get 401 from the fallback policy before routing says 404.
        await using var disabled = new TimeOpsApiFactory();

        var response = await PostListToolsAsync(await disabled.CreateSignedInClientAsync(), apiKey: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Start_EnabledWithoutKey_Fails()
    {
        await using var noKey = new McpWithoutKeyApiFactory();

        var error = Assert.ThrowsAny<Exception>(() => noKey.CreateClient());

        Assert.Contains(McpOptions.InvalidMessage, error.ToString());
    }

    private async Task<McpClient> ConnectAsync(string apiKey)
    {
        var http = api.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, McpSetup.Route),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { [HeaderNames.Authorization] = $"{BearerScheme} {apiKey}" },
        }, http, loggerFactory: null, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: Ct);
    }

    private static Task<HttpResponseMessage> PostListToolsAsync(HttpClient client, string? apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, McpSetup.Route)
        {
            Content = new StringContent(JsonRpcListTools, Encoding.UTF8, JsonMediaType),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonMediaType));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(EventStreamMediaType));
        if (apiKey is not null) request.Headers.Authorization = new AuthenticationHeaderValue(BearerScheme, apiKey);
        return client.SendAsync(request, Ct);
    }

    public sealed class McpApiFactory : TimeOpsApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(EnabledSetting, bool.TrueString);
            builder.UseSetting(ApiKeySetting, TestApiKey);
        }
    }

    private sealed class McpWithoutKeyApiFactory : TimeOpsApiFactory
    {
        protected override bool DropsDatabaseOnDispose => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(EnabledSetting, bool.TrueString);
        }
    }
}
