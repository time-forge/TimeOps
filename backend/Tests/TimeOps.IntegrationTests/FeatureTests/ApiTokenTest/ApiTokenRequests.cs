using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.ApiTokens;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;

/// <summary>Routes and helpers shared by the token tests.</summary>
internal static class ApiTokenRequests
{
    public const string Mine = ApiRoutes.Prefix + ApiTokenEndpoints.MineGroup;
    public const string All = ApiRoutes.Prefix + ApiTokenEndpoints.AdminGroup;
    public const string UserPassword = "Test-Passw0rd!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static CreateApiTokenRequest Request(string? name = null, IReadOnlyList<Guid>? workspaceIds = null, bool allWorkspaces = false,
        IReadOnlyList<string>? scopes = null, int expiresInDays = ApiToken.DefaultExpiryDays) =>
        new(name ?? $"token {Guid.NewGuid():N}", scopes ?? [ApiTokenScopes.McpRead], allWorkspaces, workspaceIds ?? [], expiresInDays);

    public static async Task<CreatedApiTokenResponse> CreateAsync(HttpClient client, CreateApiTokenRequest request) =>
        await ApiAssert.Success<CreatedApiTokenResponse>(await client.PostAsJsonAsync(Mine, request, TestJson.Options, Ct));

    public static async Task<IReadOnlyList<ApiTokenResponse>> ListMineAsync(HttpClient client) =>
        await ApiAssert.Success<IReadOnlyList<ApiTokenResponse>>(await client.GetAsync(Mine, Ct));

    /// <summary>A new user with <paramref name="role"/>, signed in (cookie kept by the client). Setup must be done first.</summary>
    public static async Task<(User User, HttpClient Client)> CreateSignedInUserAsync(TimeOpsApiFactory api, string role = Roles.User)
    {
        await api.CreateSignedInClientAsync();
        var email = $"{Guid.NewGuid():N}@timeops.test";
        User user;
        using (var scope = api.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            user = new User(email, DateTime.UtcNow);
            Assert.True((await users.CreateAsync(user, UserPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }

        var client = api.CreateClient();
        (await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(email, UserPassword, false), Ct)).EnsureSuccessStatusCode();
        return (user, client);
    }
}
