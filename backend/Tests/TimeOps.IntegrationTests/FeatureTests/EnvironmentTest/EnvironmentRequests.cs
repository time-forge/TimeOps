using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Environments;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.EnvironmentTest;

/// <summary>Request builders and calls shared by the environment tests.</summary>
internal static class EnvironmentRequests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string Url(TestWorkspace ws, string suffix = "") => ws.Url(EnvironmentEndpoints.Group + suffix);

    public static CreateEnvironmentRequest Create(string name, bool isProtected = false, params EnvironmentRuleRequest[] rules) =>
        new(name, null, null, isProtected, rules);

    public static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, CreateEnvironmentRequest request) =>
        ws.Client.PostAsJsonAsync(Url(ws), request, TestJson.Options, Ct);

    public static async Task<EnvironmentResponse> CreateAsync(TestWorkspace ws, CreateEnvironmentRequest request) =>
        await ApiAssert.Success<EnvironmentResponse>(await PostAsync(ws, request));

    public static async Task<IReadOnlyList<EnvironmentResponse>> ListAsync(TestWorkspace ws) =>
        await ApiAssert.Success<IReadOnlyList<EnvironmentResponse>>(await ws.Client.GetAsync(Url(ws), Ct));

    public static Task<HttpResponseMessage> MatchAsync(TestWorkspace ws, Guid clusterId, string @namespace) =>
        ws.Client.GetAsync(Url(ws, $"/match?clusterId={clusterId}&namespace={@namespace}"), Ct);
}
