using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Net.Http.Headers;
using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Auth;
using TimeOps.Contracts.SecurityRules;
using TimeOps.IntegrationTests.FeatureTests.AuthTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecurityTest.Rules;

/// <summary>An Api that really counts requests, behind a trusted proxy network.</summary>
public class SecurityRuleFactory : TimeOpsApiFactory
{
    public const string Proxy = "172.20.0.3";
    private const string ProxyNetwork = "172.20.0.0/16";

    protected override bool AppliesRateLimits => true;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting(ProxyTrustOptions.TrustedProxiesSetting, ProxyNetwork);
    }

    /// <summary>A client, not signed in, whose TCP address is <paramref name="peer"/>.</summary>
    public HttpClient ClientFrom(string peer) =>
        new(Server.CreateHandler(context => context.Connection.RemoteIpAddress = IPAddress.Parse(peer))) { BaseAddress = Server.BaseAddress };

    /// <summary>The system admin at <paramref name="peer"/>.</summary>
    public async Task<HttpClient> AdminFromAsync(string peer)
    {
        var client = ClientFrom(peer);
        client.DefaultRequestHeaders.Add(HeaderNames.Cookie, await GetAuthCookieAsync());
        return client;
    }

    public async Task<HttpResponseMessage> GetAsync(string path, string peer)
    {
        using var http = ClientFrom(peer);
        return await http.GetAsync(path, TestContext.Current.CancellationToken);
    }

    /// <summary>An attempt on an unknown account, so the account lockout never plays a part.</summary>
    public async Task<HttpResponseMessage> SignInAsync(string peer, string? forwardedFor = null, string path = AuthRoutes.Login)
    {
        using var http = ClientFrom(peer);
        if (forwardedFor is not null) http.DefaultRequestHeaders.Add(ForwardedHeadersDefaults.XForwardedForHeaderName, forwardedFor);
        return await http.PostAsJsonAsync(path, new LoginRequest("nobody@timeops.test", "Wrong-Passw0rd!", RememberMe: false),
            TestContext.Current.CancellationToken);
    }
}

internal static class SecurityRuleRequests
{
    public const string Route = ApiRoutes.Prefix + SecurityRuleEndpoints.Group;
    public const int MinLimit = 5;

    /// <summary>At most 5 requests per minute below <paramref name="path"/>.</summary>
    public static CreateSecurityRuleRequest Limit(string path, string name = "Test limit",
        SecurityRuleAction action = SecurityRuleAction.Block, bool enabled = true) =>
        new(name, SecurityRuleKind.RateLimit, action, enabled,
            [[new SecurityRuleCondition(SecurityRuleField.Path, SecurityRuleOperator.StartsWith, [path])]],
            new SecurityRuleRateLimit(MinLimit, 60));

    /// <summary>A custom rule on the client's address.</summary>
    public static CreateSecurityRuleRequest Address(SecurityRuleOperator op, params string[] addresses) =>
        new("Test addresses", SecurityRuleKind.Custom, SecurityRuleAction.Block, true,
            [[new SecurityRuleCondition(SecurityRuleField.ClientIp, op, addresses)]], null);

    /// <summary>The same rule, sent back.</summary>
    public static UpdateSecurityRuleRequest Edit(this SecurityRuleResponse rule) =>
        new(rule.Name, rule.Action, rule.Enabled, rule.Conditions, rule.RateLimit, rule.ChangeToken);

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, CreateSecurityRuleRequest request) =>
        client.PostAsJsonAsync(Route, request, TestJson.Options, TestContext.Current.CancellationToken);

    public static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid id, UpdateSecurityRuleRequest request) =>
        client.PutAsJsonAsync($"{Route}/{id}", request, TestJson.Options, TestContext.Current.CancellationToken);

    public static Task<HttpResponseMessage> DeleteAsync(HttpClient client, Guid id) =>
        client.DeleteAsync($"{Route}/{id}", TestContext.Current.CancellationToken);

    public static async Task<SecurityRuleResponse> CreateAsync(HttpClient client, CreateSecurityRuleRequest request) =>
        await ApiAssert.Success<SecurityRuleResponse>(await PostAsync(client, request));

    public static async Task<SecurityRuleResponse> UpdateAsync(HttpClient client, Guid id, UpdateSecurityRuleRequest request) =>
        await ApiAssert.Success<SecurityRuleResponse>(await PutAsync(client, id, request));

    public static async Task<SecurityRuleListResponse> ListAsync(HttpClient client) =>
        await ApiAssert.Success<SecurityRuleListResponse>(await client.GetAsync(Route, TestContext.Current.CancellationToken));

    public static async Task<SecurityRuleResponse> SignInRuleAsync(HttpClient client) =>
        (await ListAsync(client)).Items.Single(r => r.IsSystem);
}
