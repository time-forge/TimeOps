using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Servers;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ServerTest;

/// <summary>Request builders and calls shared by the server tests.</summary>
internal static class ServerRequests
{
    public const string Password = "Server-Passw0rd!";
    public const string Username = "deploy";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string PrivateKey => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "id_ed25519"));

    /// <summary>Fingerprint of Fixtures/id_ed25519 (ssh-keygen -lf).</summary>
    public const string PrivateKeyFingerprint = "SHA256:xn6lWOEe9acqZQb5yu9zrSHCVsGYKNsLQirYyPyY9ZY";

    /// <summary>A unique host per test, so host key rotation in one test never affects another.</summary>
    public static string NewHost(string prefix = "web") => $"{prefix}.{Guid.NewGuid():N}.test";

    public static CreateServerRequest Create(string host, string? name = null, ServerAuth? auth = null, string? credentialName = null) =>
        new(name ?? host.Split('.')[1], host, 22, Username, auth ?? new PasswordServerAuth(Password), credentialName,
            FakeSshConnector.FingerprintOf(host));

    public static async Task<ServerDetailResponse> CreateAsync(TestWorkspace ws, CreateServerRequest request) =>
        await ApiAssert.Success<ServerDetailResponse>(await PostCreateAsync(ws, request));

    public static Task<HttpResponseMessage> PostCreateAsync(TestWorkspace ws, CreateServerRequest request) =>
        ws.Client.PostAsJsonAsync(ws.Url(ServerEndpoints.Group), request, TestJson.Options, Ct);

    public static Task<HttpResponseMessage> TestAsync(TestWorkspace ws, TestConnectionRequest request) =>
        ws.Client.PostAsJsonAsync(ws.Url(ServerEndpoints.Group + ServerEndpoints.TestConnection), request, TestJson.Options, Ct);

    public static string ById(TestWorkspace ws, Guid serverId) => ws.Url($"{ServerEndpoints.Group}/{serverId}");
}
