using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Net.Http.Headers;
using TimeOps.Api.Extensions;
using TimeOps.Api.Hubs;
using TimeOps.Application.Common;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.RequestForgery;

/// <summary>
/// docs/security.md SEC-01: hubs accept only same-origin browser connections, for every method (the WebSocket
/// handshake, server-sent events and long polling are GET requests that carry the session cookie).
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class HubOriginTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string SameSite = "same-site";
    private const string CrossSite = "cross-site";
    private const string ForeignOrigin = "https://evil.example.com";

    /// <summary>Same host as the test server, another port: same-site for the cookie, but another origin.</summary>
    private const string OtherPortOrigin = "http://localhost:3000";

    /// <summary>Sent by sandboxed frames and file: pages.</summary>
    private const string NullOrigin = "null";

    public static TheoryData<string> Hubs => [RunsHub.Route, BuildsHub.Route, PipelinesHub.Route, TerminalHub.Route];

    public static TheoryData<string, string> HubsAndOtherSites => new()
    {
        { RunsHub.Route, SameSite },
        { RunsHub.Route, CrossSite },
        { BuildsHub.Route, SameSite },
        { BuildsHub.Route, CrossSite },
        { PipelinesHub.Route, SameSite },
        { PipelinesHub.Route, CrossSite },
        { TerminalHub.Route, SameSite },
        { TerminalHub.Route, CrossSite },
    };

    public static TheoryData<string, string> HubsAndForeignOrigins => new()
    {
        { RunsHub.Route, ForeignOrigin },
        { RunsHub.Route, OtherPortOrigin },
        { RunsHub.Route, NullOrigin },
        { BuildsHub.Route, ForeignOrigin },
        { BuildsHub.Route, OtherPortOrigin },
        { BuildsHub.Route, NullOrigin },
        { PipelinesHub.Route, ForeignOrigin },
        { PipelinesHub.Route, OtherPortOrigin },
        { PipelinesHub.Route, NullOrigin },
        { TerminalHub.Route, ForeignOrigin },
        { TerminalHub.Route, OtherPortOrigin },
        { TerminalHub.Route, NullOrigin },
    };

    /// <summary>The test server's own origin (<c>http://localhost</c>).</summary>
    private string OwnOrigin => api.Server.BaseAddress.GetLeftPart(UriPartial.Authority);

    [Theory]
    [MemberData(nameof(HubsAndOtherSites))]
    public async Task Get_FromAnotherSite_ReturnsForbidden(string hub, string fetchSite)
    {
        var client = await api.CreateSignedInClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, hub);
        request.Headers.Add(SameOriginGuard.FetchSiteHeader, fetchSite);

        await ApiAssert.Error(await client.SendAsync(request, Ct), HttpStatusCode.Forbidden, CommonErrors.Codes.Forbidden);
    }

    [Theory]
    [MemberData(nameof(HubsAndForeignOrigins))]
    public async Task Get_WithForeignOriginAndNoFetchSite_ReturnsForbidden(string hub, string origin)
    {
        var client = await api.CreateSignedInClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, hub);
        request.Headers.Add(HeaderNames.Origin, origin);

        await ApiAssert.Error(await client.SendAsync(request, Ct), HttpStatusCode.Forbidden, CommonErrors.Codes.Forbidden);
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task Get_SameOrigin_IsNotForbidden(string hub)
    {
        var client = await api.CreateSignedInClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, hub);
        request.Headers.Add(SameOriginGuard.FetchSiteHeader, SameOriginGuard.SameOrigin);

        // SignalR itself answers (no connection id): the guard let it through.
        Assert.NotEqual(HttpStatusCode.Forbidden, (await client.SendAsync(request, Ct)).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task Connect_WithOwnOrigin_Succeeds(string hub)
    {
        await using var connection = await BuildAsync(hub, HeaderNames.Origin, OwnOrigin);

        await connection.StartAsync(Ct);

        Assert.Equal(HubConnectionState.Connected, connection.State);
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task Connect_SameOriginFetchSite_Succeeds(string hub)
    {
        await using var connection = await BuildAsync(hub, SameOriginGuard.FetchSiteHeader, SameOriginGuard.SameOrigin);

        await connection.StartAsync(Ct);

        Assert.Equal(HubConnectionState.Connected, connection.State);
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task Connect_WithForeignOrigin_IsRefused(string hub)
    {
        await using var connection = await BuildAsync(hub, HeaderNames.Origin, ForeignOrigin);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync(Ct));

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
    }

    /// <summary>A signed-in connection (long polling: the test server has no real sockets) sending one extra header.</summary>
    private async Task<HubConnection> BuildAsync(string hub, string header, string value)
    {
        var cookie = await api.GetAuthCookieAsync();
        return new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, hub.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers[HeaderNames.Cookie] = cookie;
                options.Headers[header] = value;
            })
            .Build();
    }
}
