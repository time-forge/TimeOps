using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Tree;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class ResourceTreeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Ns = "apps";

    private static JsonObject Obj(string name, string uid, string? ownerUid = null, string? json = null)
    {
        var obj = json is null ? new JsonObject() : (JsonObject)JsonNode.Parse(json)!;
        var metadata = new JsonObject { ["name"] = name, ["namespace"] = Ns, ["uid"] = uid, ["creationTimestamp"] = "2026-11-12T08:00:00Z" };
        if (ownerUid is not null) metadata["ownerReferences"] = new JsonArray(new JsonObject { ["uid"] = ownerUid });
        obj["metadata"] = metadata;
        return obj;
    }

    private static StubKubernetesApi Api()
    {
        var api = new StubKubernetesApi().WithDiscovery();
        api.Objects[$"/apis/apps/v1/namespaces/{Ns}/deployments/web"] = Obj("web", "d1", json: """
            {"spec":{"replicas":2},"status":{"observedGeneration":1,"replicas":2,"updatedReplicas":2,"availableReplicas":2,"readyReplicas":2}}
            """);
        api.Objects[$"/apis/apps/v1/namespaces/{Ns}/replicasets/web-586f"] = Obj("web-586f", "rs1", "d1", """
            {"metadata":{},"spec":{"replicas":2},"status":{"readyReplicas":2}}
            """);
        api.Objects[$"/apis/apps/v1/namespaces/{Ns}/replicasets/other-1"] = Obj("other-1", "rs-other", "someone-else");
        api.Objects[$"/api/v1/namespaces/{Ns}/pods/web-586f-a"] = Obj("web-586f-a", "p1", "rs1", """
            {"status":{"phase":"Running","containerStatuses":[{"name":"web","ready":true,"state":{"running":{}}}]}}
            """);
        api.Objects[$"/api/v1/namespaces/{Ns}/pods/web-586f-b"] = Obj("web-586f-b", "p2", "rs1", """
            {"status":{"phase":"Running","containerStatuses":[{"name":"web","ready":false,"state":{"waiting":{"reason":"CrashLoopBackOff"}}}]}}
            """);
        api.Objects[$"/api/v1/namespaces/{Ns}/pods/unrelated"] = Obj("unrelated", "p9");
        api.Objects[$"/api/v1/namespaces/{Ns}/services/web"] = Obj("web", "s1", json: """{"spec":{"type":"ClusterIP"}}""");
        api.Objects[$"/apis/discovery.k8s.io/v1/namespaces/{Ns}/endpointslices/web-x1"] = Obj("web-x1", "es1", "s1");
        api.Objects[$"/api/v1/namespaces/{Ns}/secrets/db"] = Obj("db", "sec1", json: """{"data":{"P":"aHVudGVyMg=="}}""");
        return api;
    }

    private static readonly IReadOnlyList<InventoryItem> Inventory =
    [
        new("apps/v1", "Deployment", Ns, "web"),
        new("v1", "Service", Ns, "web"),
        new("v1", "Secret", Ns, "db"),
        new("v1", "ConfigMap", Ns, "gone"),
    ];

    private static async Task<ResourceTree> BuildAsync(StubKubernetesApi api, IReadOnlyList<InventoryItem>? inventory = null)
    {
        await using var session = api.Session();
        return await ResourceTreeBuilder.BuildAsync(session, inventory ?? Inventory, Ns, Ct);
    }

    [Fact]
    public async Task Build_LinksChildrenByOwnerUid_SkipsOthers()
    {
        var tree = await BuildAsync(Api());

        TreeNode N(string name, string kind) => Assert.Single(tree.Nodes, n => n.Name == name && n.Kind == kind);
        Assert.Equal(["d1"], N("web-586f", "ReplicaSet").ParentUids);
        Assert.Equal(["rs1"], N("web-586f-a", "Pod").ParentUids);
        Assert.Equal(["s1"], N("web-x1", "EndpointSlice").ParentUids);
        Assert.DoesNotContain(tree.Nodes, n => n.Name is "other-1" or "unrelated");
        Assert.True(N("web", "Deployment").Managed);
        Assert.False(N("web-586f-a", "Pod").Managed);
        Assert.Equal(new DateTime(2026, 11, 12, 8, 0, 0, DateTimeKind.Utc), N("web", "Deployment").CreatedAt);
        Assert.False(tree.Truncated);
    }

    [Fact]
    public async Task Build_Health_PerNodeAndWorstManaged()
    {
        var tree = await BuildAsync(Api());

        var crashing = Assert.Single(tree.Nodes, n => n.Name == "web-586f-b");
        Assert.Equal((TreeHealth.Degraded, "CrashLoopBackOff"), (crashing.Health, crashing.HealthMessage));
        Assert.Equal(TreeHealth.Healthy, Assert.Single(tree.Nodes, n => n.Name == "web-586f-a").Health);
        var gone = Assert.Single(tree.Nodes, n => n.Name == "gone");
        Assert.Equal((TreeHealth.Missing, (string?)null, (JsonObject?)null), (gone.Health, gone.Uid, gone.Live));
        // Managed nodes only: the Deployment is healthy, the ConfigMap is missing; the crashing pod does not count.
        Assert.Equal(TreeHealth.Missing, tree.Health);
    }

    [Fact]
    public async Task Build_SecretData_NeverInTheTree()
    {
        var tree = await BuildAsync(Api());

        var secret = Assert.Single(tree.Nodes, n => n.Kind == "Secret");
        Assert.DoesNotContain("aHVudGVyMg==", secret.Live!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Build_UnknownKind_IsUnknownNode()
    {
        var tree = await BuildAsync(Api(), [new("example.org/v1", "Gadget", Ns, "g")]);

        Assert.Equal(TreeHealth.Unknown, Assert.Single(tree.Nodes).Health);
        Assert.Equal(TreeHealth.Unknown, tree.Health);
    }

    [Fact]
    public async Task Build_NothingDeployed_IsMissing()
    {
        var tree = await BuildAsync(Api(), []);

        Assert.Empty(tree.Nodes);
        Assert.Equal(TreeHealth.Missing, tree.Health);
    }

    [Fact]
    public async Task Build_OnlyListsChildKindsOfPresentOwners()
    {
        var api = Api();

        await BuildAsync(api, [new("v1", "ConfigMap", Ns, "gone")]);

        Assert.DoesNotContain(api.Requests, r => r.PathAndQuery.Contains("/pods", StringComparison.Ordinal)
                                                 || r.PathAndQuery.Contains("/replicasets", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Build_CronJobJobPod_AndStatefulSetPod_Chains()
    {
        var api = new StubKubernetesApi().WithDiscovery();
        api.Objects[$"/apis/batch/v1/namespaces/{Ns}/cronjobs/backup"] = Obj("backup", "cj1");
        api.Objects[$"/apis/batch/v1/namespaces/{Ns}/jobs/backup-29"] = Obj("backup-29", "j1", "cj1", """{"status":{"succeeded":1}}""");
        api.Objects[$"/api/v1/namespaces/{Ns}/pods/backup-29-x"] = Obj("backup-29-x", "jp1", "j1", """{"status":{"phase":"Succeeded"}}""");
        api.Objects[$"/apis/apps/v1/namespaces/{Ns}/statefulsets/db"] = Obj("db", "ss1");
        api.Objects[$"/api/v1/namespaces/{Ns}/pods/db-0"] = Obj("db-0", "sp1", "ss1");

        var tree = await BuildAsync(api, [new("batch/v1", "CronJob", Ns, "backup"), new("apps/v1", "StatefulSet", Ns, "db")]);

        Assert.Equal(["cj1"], Assert.Single(tree.Nodes, n => n.Name == "backup-29").ParentUids);
        Assert.Equal(["j1"], Assert.Single(tree.Nodes, n => n.Name == "backup-29-x").ParentUids);
        Assert.Equal(["ss1"], Assert.Single(tree.Nodes, n => n.Name == "db-0").ParentUids);
        Assert.Equal(5, tree.Nodes.Count);
    }

    [Theory]
    [InlineData("""{"status":{"phase":"Pending"}}""", TreeHealth.Progressing)]
    [InlineData("""{"status":{"phase":"Succeeded"}}""", TreeHealth.Healthy)]
    [InlineData("""{"status":{"phase":"Failed","reason":"Evicted"}}""", TreeHealth.Degraded)]
    [InlineData("""{"status":{"phase":"Pending","containerStatuses":[{"ready":false,"state":{"waiting":{"reason":"ImagePullBackOff"}}}]}}""",
        TreeHealth.Degraded)]
    [InlineData("""{"status":{"phase":"Running","containerStatuses":[{"ready":false,"state":{"running":{}}}]}}""", TreeHealth.Progressing)]
    public void PodHealth_Table(string json, TreeHealth expected) =>
        Assert.Equal(expected, TreeHealthChecks.Evaluate("v1", "Pod", (JsonObject)JsonNode.Parse(json)!).Health);

    [Theory]
    [InlineData("apps/v1", "Deployment", """{"spec":{"paused":true}}""", TreeHealth.Suspended)]
    [InlineData("batch/v1", "CronJob", """{"spec":{"suspend":true}}""", TreeHealth.Suspended)]
    [InlineData("v1", "Service", """{"spec":{"type":"LoadBalancer"}}""", TreeHealth.Progressing)]
    [InlineData("v1", "Service", """{"spec":{"type":"LoadBalancer"},"status":{"loadBalancer":{"ingress":[{"ip":"1.2.3.4"}]}}}""",
        TreeHealth.Healthy)]
    [InlineData("apps/v1", "ReplicaSet", """{"spec":{"replicas":3},"status":{"readyReplicas":1}}""", TreeHealth.Progressing)]
    [InlineData("apps/v1", "Deployment",
        """{"spec":{"replicas":1},"status":{"conditions":[{"type":"Progressing","reason":"ProgressDeadlineExceeded"}]}}""", TreeHealth.Degraded)]
    [InlineData("v1", "ConfigMap", "{}", TreeHealth.Healthy)]
    public void KindHealth_Table(string apiVersion, string kind, string json, TreeHealth expected) =>
        Assert.Equal(expected, TreeHealthChecks.Evaluate(apiVersion, kind, (JsonObject)JsonNode.Parse(json)!).Health);
}
