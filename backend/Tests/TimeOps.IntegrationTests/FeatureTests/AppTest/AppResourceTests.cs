using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>The application's live tree (inventory + children, health) and "source changed since the last apply".</summary>
public sealed class AppResourceTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string SecretValue = "tree-secret-value-77";

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..10];

    private const string AppYaml = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web }
        spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx:1.27 } ] } } }
        ---
        apiVersion: v1
        kind: Service
        metadata: { name: web }
        spec: { type: NodePort, ports: [ { port: 80, nodePort: 30080, protocol: TCP } ] }
        ---
        apiVersion: v1
        kind: Secret
        metadata: { name: db }
        stringData: { P: "${{ secrets.DB_PASSWORD }}" }
        """;

    private async Task<(TestWorkspace Ws, AppResponse App, string Ns)> AppliedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SecretRequests.CreateAsync(ws, "DB_PASSWORD", SecretValue);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var ns = Ns();
        api.Kube.StatusAfterApply[$"/apis/apps/v1/namespaces/{ns}/deployments/web"] = new JsonObject
        {
            ["observedGeneration"] = 1000, ["replicas"] = 1, ["updatedReplicas"] = 1, ["availableReplicas"] = 1, ["readyReplicas"] = 1,
        };
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", ns, AppSourceType.Yaml, null, null, null, null,
            AppYaml, false, false, null));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        return (ws, app, ns);
    }

    /// <summary>What the cluster creates by itself: a ReplicaSet owned by the Deployment, and its Pod.</summary>
    private void SeedChildren(string ns, string podJson)
    {
        var deploymentUid = (string)api.Kube.Objects[$"/apis/apps/v1/namespaces/{ns}/deployments/web"]["metadata"]!["uid"]!;
        var rs = (JsonObject)JsonNode.Parse("""
            {"metadata":{"name":"web-586f","annotations":{"deployment.kubernetes.io/revision":"3"}},
             "spec":{"replicas":1,"template":{"spec":{"containers":[{"name":"web","image":"nginx:1.27"}]}}},"status":{"readyReplicas":1}}
            """)!;
        rs["metadata"]!["namespace"] = ns;
        rs["metadata"]!["uid"] = "rs-" + ns;
        rs["metadata"]!["ownerReferences"] = new JsonArray(new JsonObject { ["uid"] = deploymentUid });
        api.Kube.Objects[$"/apis/apps/v1/namespaces/{ns}/replicasets/web-586f"] = rs;
        var pod = (JsonObject)JsonNode.Parse(podJson)!;
        pod["metadata"] = JsonNode.Parse($$"""{"name":"web-586f-x","namespace":"{{ns}}","uid":"pod-{{ns}}","ownerReferences":[{"uid":"rs-{{ns}}"}]}""");
        pod["spec"] = JsonNode.Parse("""{"containers":[{"name":"web","image":"nginx:1.27"}]}""");
        api.Kube.Objects[$"/api/v1/namespaces/{ns}/pods/web-586f-x"] = pod;
    }

    private static async Task<HttpResponseMessage> TreeAsync(TestWorkspace ws, Guid appId) =>
        await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{appId}/resources"), Ct);

    private static async Task<AppResponse> AppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<AppResponse>(await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{appId}"), Ct));

    [Fact]
    public async Task Tree_AfterApply_ManagedObjectsChildrenAndDisplayFields()
    {
        var (ws, app, ns) = await AppliedAsync();
        SeedChildren(ns, """{"status":{"phase":"Running","containerStatuses":[{"name":"web","ready":true,"restartCount":2,"state":{"running":{}}}]}}""");

        var response = await TreeAsync(ws, app.Id);
        var tree = await ApiAssert.Success<AppResourceTreeResponse>(response);

        Assert.Equal(AppHealth.Healthy, tree.Health);
        AppResourceNodeResponse N(string kind, string name) => Assert.Single(tree.Nodes, n => n.Kind == kind && n.Name == name);
        var deployment = N("Deployment", "web");
        Assert.True(deployment.Managed);
        Assert.Equal(("deployments", "1/1"), (deployment.ResourceKind, deployment.Ready));
        Assert.Equal(["nginx:1.27"], deployment.Images);
        var rs = N("ReplicaSet", "web-586f");
        Assert.Equal([deployment.Uid!], rs.ParentUids);
        Assert.Equal((false, "replicasets", "3"), (rs.Managed, rs.ResourceKind, rs.Revision));
        var pod = N("Pod", "web-586f-x");
        Assert.Equal(["rs-" + ns], pod.ParentUids);
        Assert.Equal(("pods", "1/1", "Running", (int?)2), (pod.ResourceKind, pod.Ready, pod.Status, pod.Restarts));
        var service = N("Service", "web");
        Assert.Equal("NodePort", service.ServiceType);
        Assert.Equal(["80:30080/TCP"], service.Ports);
        Assert.True(N("Secret", "db").Managed);
        Assert.DoesNotContain(SecretValue, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tree_CrashingPod_IsDegradedChild_AppHealthFromManagedOnly()
    {
        var (ws, app, ns) = await AppliedAsync();
        SeedChildren(ns, """{"status":{"phase":"Running","containerStatuses":[{"name":"web","ready":false,"state":{"waiting":{"reason":"CrashLoopBackOff"}}}]}}""");

        var tree = await ApiAssert.Success<AppResourceTreeResponse>(await TreeAsync(ws, app.Id));

        var pod = Assert.Single(tree.Nodes, n => n.Kind == "Pod");
        Assert.Equal((AppHealth.Degraded, "CrashLoopBackOff", "CrashLoopBackOff"), (pod.Health, pod.HealthMessage, pod.Status));
        Assert.Equal(AppHealth.Healthy, tree.Health); // the Deployment still reports its replicas ready
    }

    [Fact]
    public async Task Tree_DeletedInCluster_IsMissing()
    {
        var (ws, app, ns) = await AppliedAsync();
        api.Kube.Objects.Remove($"/api/v1/namespaces/{ns}/services/web");

        var tree = await ApiAssert.Success<AppResourceTreeResponse>(await TreeAsync(ws, app.Id));

        var service = Assert.Single(tree.Nodes, n => n.Kind == "Service");
        Assert.Equal((AppHealth.Missing, (string?)null), (service.Health, service.Uid));
        Assert.Equal(AppHealth.Missing, tree.Health);
    }

    [Fact]
    public async Task Tree_NeverApplied_MissingWithoutClusterCall()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", Ns(), AppSourceType.Yaml, null, null, null, null,
            "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: c }", false, false, null));
        var sessionsBefore = api.Sessions.Count;

        var tree = await ApiAssert.Success<AppResourceTreeResponse>(await TreeAsync(ws, app.Id));

        Assert.Equal((AppHealth.Missing, 0), (tree.Health, tree.Nodes.Count));
        Assert.Equal(sessionsBefore, api.Sessions.Count);
    }

    [Fact]
    public async Task Tree_UnknownApp_NotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await TreeAsync(ws, Guid.NewGuid()), HttpStatusCode.NotFound, AppErrors.Codes.NotFound);
    }

    [Fact]
    public async Task SourceChanged_FalseAfterApply_TrueAfterEdit_FalseAfterResaveOfSameSource()
    {
        var (ws, app, ns) = await AppliedAsync();
        Assert.False((await AppAsync(ws, app.Id)).SourceChanged);

        UpdateAppRequest Update(string yaml) => new(AppSourceType.Yaml, null, null, null, null, yaml, false, false, null);
        async Task PutAsync(string yaml) => await ApiAssert.Success<AppResponse>(await ws.Client.PutAsJsonAsync(
            ws.Url($"{AppEndpoints.Group}/{app.Id}"), Update(yaml), TestJson.Options, Ct));

        await PutAsync(AppYaml); // same text, new ciphertext
        Assert.False((await AppAsync(ws, app.Id)).SourceChanged);

        await PutAsync(AppYaml.Replace("nginx:1.27", "nginx:1.28", StringComparison.Ordinal));
        Assert.True((await AppAsync(ws, app.Id)).SourceChanged);

        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        Assert.False((await AppAsync(ws, app.Id)).SourceChanged);
    }

    [Fact]
    public async Task SourceChanged_NeverApplied_False()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);

        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", Ns(), AppSourceType.Yaml, null, null, null, null,
            "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: c }", false, false, null));

        Assert.False(app.SourceChanged);
    }
}
