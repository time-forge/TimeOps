using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using TimeOps.Contracts.Auth;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using Xunit;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>A signed-in user who is not a system admin. <paramref name="Cookie"/> is its session, for a SignalR client.</summary>
public sealed record TestMember(Guid UserId, HttpClient Client, string Cookie)
{
    private const string CookieHeader = "Cookie";
    private const string SetCookieHeader = "Set-Cookie";

    /// <param name="role">Its role in <paramref name="ws"/>; null = no role anywhere.</param>
    public static async Task<TestMember> CreateAsync(TimeOpsApiFactory api, TestWorkspace ws, string? role)
    {
        var (user, _) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        if (role is not null) await ws.AddMemberAsync(api, user.Id, role);
        var client = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var login = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(user.Email!, ApiTokenRequests.UserPassword, false),
            TestContext.Current.CancellationToken);
        login.EnsureSuccessStatusCode();
        var cookie = login.Headers.GetValues(SetCookieHeader).Single().Split(';')[0];
        client.DefaultRequestHeaders.Add(CookieHeader, cookie);
        return new TestMember(user.Id, client, cookie);
    }
}
