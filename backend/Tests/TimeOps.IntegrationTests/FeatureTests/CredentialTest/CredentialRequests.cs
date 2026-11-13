using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Credentials;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.CredentialTest;

/// <summary>Request builders and calls shared by every test that needs a library credential.</summary>
internal static class CredentialRequests
{
    public const string Token = "ghp_credentialT0kenValue";
    public const string Password = "Credential-Passw0rd!";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static CreateCredentialRequest TokenRequest(string name, string? username = null, string token = Token) =>
        new(name, CredentialKind.Token, null, username, null, token, null, null);

    public static CreateCredentialRequest UsernamePasswordRequest(string name, string username = ServerRequests.Username) =>
        new(name, CredentialKind.UsernamePassword, null, username, Password, null, null, null);

    public static CreateCredentialRequest SshKeyRequest(string name) =>
        new(name, CredentialKind.SshKey, null, null, null, null, ServerRequests.PrivateKey, null);

    public static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, CreateCredentialRequest request) =>
        ws.Client.PostAsJsonAsync(ws.Url(CredentialEndpoints.Group), request, TestJson.Options, Ct);

    public static async Task<CredentialResponse> CreateAsync(TestWorkspace ws, CreateCredentialRequest request) =>
        await ApiAssert.Success<CredentialResponse>(await PostAsync(ws, request));

    public static string ById(TestWorkspace ws, Guid credentialId) => ws.Url($"{CredentialEndpoints.Group}/{credentialId}");
}
