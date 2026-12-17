using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Clusters;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Clusters;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using ClusterStatus = TimeOps.Contracts.Clusters.ClusterStatus;

namespace TimeOps.IntegrationTests.FeatureTests.ClusterTest;

public sealed class ClusterImportTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string KubeconfigUrl(TestWorkspace ws, Guid id) => ClusterRequests.ById(ws, id) + ClusterEndpoints.KubeconfigSuffix;

    /// <summary>A secret-looking value of the fixture kubeconfig (its bearer token).</summary>
    private const string FixtureToken = "test-token";

    [Fact]
    public async Task Import_K3sYamlWithApiServer_CreatesReadyCluster()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var cluster = await ClusterRequests.ImportAsync(ws, apiServer: "https://203.0.113.10:6443");

        Assert.Equal(ClusterSource.Kubeconfig, cluster.Source);
        Assert.Equal("https://203.0.113.10:6443", cluster.ApiServer);
        Assert.Equal("default", cluster.Context);
        Assert.Equal(ClusterStatus.Ready, cluster.Status);
        Assert.Equal("v1.37.1+k3s1", cluster.KubeVersion);
        Assert.Equal(2, cluster.NodeCount);
        Assert.Empty(cluster.Nodes);
        Assert.True(cluster.InsecureTls); // the fixture kubeconfig sets insecure-skip-tls-verify
        Assert.Contains(api.Sessions, s => s.Server == new Uri("https://203.0.113.10:6443"));
    }

    [Fact]
    public async Task Import_LoopbackWithoutApiServer_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ClusterRequests.PostImportAsync(ws, apiServer: null), HttpStatusCode.BadRequest,
            ClusterErrors.Codes.ApiServerRequired);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Import_LoopbackWithPassword_ErrorDoesNotQuoteIt()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var withPassword = TimeOps.Kubernetes.Tests.StubKubernetesApi.Kubeconfig.Replace("https://127.0.0.1:6443", "https://admin:hunter2@127.0.0.1:6443",
            StringComparison.Ordinal);
        Assert.Contains("hunter2", withPassword, StringComparison.Ordinal);

        var error = await ApiAssert.Error(await ClusterRequests.PostImportAsync(ws, kubeconfig: withPassword, apiServer: null), HttpStatusCode.BadRequest,
            ClusterErrors.Codes.ApiServerRequired);

        Assert.DoesNotContain("hunter2", error.Message, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1:6443", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Import_TokenCannotListNodes_IsReadyWithoutNodeCount()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var cluster = await ClusterRequests.ImportAsync(ws, apiServer: $"https://{ClusterApiFactory.ForbiddenNodesApiPrefix}.test:6443");

        Assert.Equal(ClusterStatus.Ready, cluster.Status);
        Assert.Equal("v1.37.1+k3s1", cluster.KubeVersion);
    }

    [Fact]
    public async Task Import_CredentialsRejected_SavedAsUnreachable()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var cluster = await ClusterRequests.ImportAsync(ws, apiServer: $"https://{ClusterApiFactory.RejectedCredentialsApiPrefix}.test:6443");

        Assert.Equal(ClusterStatus.Unreachable, cluster.Status);
        Assert.Contains("Unauthorized", cluster.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Import_UnexpectedClientError_SavedAsUnreachable()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var cluster = await ClusterRequests.ImportAsync(ws, apiServer: $"https://{ClusterApiFactory.CrashingApiPrefix}.test:6443");

        Assert.Equal(ClusterStatus.Unreachable, cluster.Status);
        Assert.Contains(nameof(InvalidOperationException), cluster.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Import_ExecAuth_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var exec = TimeOps.Kubernetes.Tests.StubKubernetesApi.Kubeconfig.Replace("user: { token: test-token }",
            "user: { exec: { apiVersion: client.authentication.k8s.io/v1beta1, command: aws } }", StringComparison.Ordinal);

        await ApiAssert.Error(await ClusterRequests.PostImportAsync(ws, kubeconfig: exec), HttpStatusCode.BadRequest,
            ClusterErrors.Codes.KubeconfigInvalid);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Import_Invalid_ErrorHasNoKubeconfigContent()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(await ClusterRequests.PostImportAsync(ws, kubeconfig: $"token: {FixtureToken} [broken"),
            HttpStatusCode.BadRequest, ClusterErrors.Codes.KubeconfigInvalid);

        Assert.DoesNotContain(FixtureToken, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Import_UnknownContext_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var error = await ApiAssert.Error(await ClusterRequests.PostImportAsync(ws, context: "prod"), HttpStatusCode.BadRequest,
            ClusterErrors.Codes.KubeconfigInvalid);

        Assert.Contains("default", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Import_NameTaken_IsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await ClusterRequests.ImportAsync(ws, "prod");

        await ApiAssert.Error(await ClusterRequests.PostImportAsync(ws, name: "prod"), HttpStatusCode.Conflict, ClusterErrors.Codes.NameTaken);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Get_NeverReturnsKubeconfig()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws);

        var single = await (await ws.Client.GetAsync(ClusterRequests.ById(ws, cluster.Id), Ct)).Content.ReadAsStringAsync(Ct);
        var list = await (await ws.Client.GetAsync(ws.Url(ClusterEndpoints.Group), Ct)).Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain(FixtureToken, single, StringComparison.Ordinal);
        Assert.DoesNotContain(FixtureToken, list, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kubeconfig\":", single, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ciphertext", single, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Import_Unreachable_SavedAsUnreachable()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var cluster = await ClusterRequests.ImportAsync(ws, apiServer: "https://unreachable.test:6443");

        Assert.Equal(ClusterStatus.Unreachable, cluster.Status);
        Assert.Contains("refused", cluster.StatusReason, StringComparison.OrdinalIgnoreCase);
        await ApiAssert.Error(await ws.Client.PostAsync(ClusterRequests.ById(ws, cluster.Id) + "/test", null, Ct), HttpStatusCode.BadGateway,
            ClusterErrors.Codes.Unreachable);
    }

    [Fact]
    public async Task Import_CertificateNotVerified_HintsCaAndTlsSan()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var cluster = await ClusterRequests.ImportAsync(ws, apiServer: "https://badtls.test:6443");

        Assert.Equal(ClusterStatus.Unreachable, cluster.Status);
        Assert.Contains("--tls-san", cluster.StatusReason, StringComparison.Ordinal);
        Assert.Contains("certificate authority", cluster.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplaceKubeconfig_UpdatesConnection()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws, apiServer: "https://unreachable.test:6443");

        var replaced = await ApiAssert.Success<ClusterResponse>(await ws.Client.PutAsJsonAsync(KubeconfigUrl(ws, cluster.Id),
            new ReplaceKubeconfigRequest(TimeOps.Kubernetes.Tests.StubKubernetesApi.Kubeconfig, null, "https://198.51.100.7:6443"), TestJson.Options, Ct));

        Assert.Equal("https://198.51.100.7:6443", replaced.ApiServer);
        Assert.Equal(ClusterStatus.Ready, replaced.Status);
    }

    [Fact]
    public async Task ReplaceKubeconfig_ServerCluster_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var fromServer = await ClusterRequests.CreateAsync(ws, "from-server");

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(KubeconfigUrl(ws, fromServer.Id),
                new ReplaceKubeconfigRequest(TimeOps.Kubernetes.Tests.StubKubernetesApi.Kubeconfig, null, "https://198.51.100.7:6443"), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ClusterErrors.Codes.NotImported);
    }

    [Fact]
    public async Task AppRun_OnImportedCluster_Applies()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.ImportAsync(ws);
        var ns = "imp-" + Guid.NewGuid().ToString("N")[..10];
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", ns, AppSourceType.Yaml, null, null, null, null,
            AppRunTests.ConfigMap(), false, false, null));

        var started = await ApiAssert.Success<AppRunResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{AppEndpoints.Group}/{app.Id}{AppRunEndpoints.AppRuns}"), new StartAppRunRequest(AppRunMode.Apply), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow.AddSeconds(30);
        AppRunDetailResponse detail;
        do
        {
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
            detail = await ApiAssert.Success<AppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{AppRunEndpoints.Group}/{started.Id}"), Ct));
        } while (detail.Run.Status is RunStatus.Queued or RunStatus.Running && DateTime.UtcNow < deadline);

        Assert.Equal(RunStatus.Succeeded, detail.Run.Status);
        Assert.True(api.Kube.Objects.ContainsKey($"/api/v1/namespaces/{ns}/configmaps/web-config"));
    }
}
