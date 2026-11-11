using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Clusters;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ClusterTest;

internal static class ClusterRequests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<Guid> K3sServerAsync(TestWorkspace ws, string prefix = FakeSshConnector.K3sPrefix) =>
        (await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(prefix)))).Id;

    public static Task<HttpResponseMessage> PostFromServerAsync(TestWorkspace ws, Guid serverId, string name = "prod") =>
        ws.Client.PostAsJsonAsync(ws.Url(ClusterEndpoints.Group + ClusterEndpoints.FromServer),
            new CreateClusterFromServerRequest(serverId, name), TestJson.Options, Ct);

    public static async Task<ClusterResponse> CreateAsync(TestWorkspace ws, string name = "prod") =>
        await ApiAssert.Success<ClusterResponse>(await PostFromServerAsync(ws, await K3sServerAsync(ws), name));

    public static string ById(TestWorkspace ws, Guid clusterId) => ws.Url($"{ClusterEndpoints.Group}/{clusterId}");

    public static Task<HttpResponseMessage> PostImportAsync(TestWorkspace ws, string? apiServer = "https://203.0.113.10:6443", string name = "imported",
        string? kubeconfig = null, string? context = null) =>
        ws.Client.PostAsJsonAsync(ws.Url(ClusterEndpoints.Group + ClusterEndpoints.Import),
            new ImportClusterRequest(name, kubeconfig ?? TimeOps.Kubernetes.Tests.StubKubernetesApi.Kubeconfig, context, apiServer), TestJson.Options, Ct);

    public static async Task<ClusterResponse> ImportAsync(TestWorkspace ws, string name = "imported", string? apiServer = "https://203.0.113.10:6443") =>
        await ApiAssert.Success<ClusterResponse>(await PostImportAsync(ws, apiServer, name));
}
