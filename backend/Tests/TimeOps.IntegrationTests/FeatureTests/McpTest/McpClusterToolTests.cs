using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TimeOps.Contracts.Clusters;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Mcp;
using TimeOps.Mcp.Tools;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ApiTokenTest.ApiTokenRequests;

namespace TimeOps.IntegrationTests.FeatureTests.McpTest;

/// <summary>Cluster tools: everything the cluster pages show, read-only, through the MCP SDK client.</summary>
public sealed class McpClusterToolTests(McpApplicationToolTests.McpClusterApiFactory api)
    : IClassFixture<McpApplicationToolTests.McpClusterApiFactory>
{
    private const string SystemNs = "kube-system";
    private const string LogLine = "coredns: listening on :53 4e2a";
    private const string SecretValue = "c2VjcmV0LXZhbHVlLTk5"; // base64 in the object; must never come back
    private const string LastApplied = "kubectl.kubernetes.io/last-applied-configuration";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<(TestWorkspace Ws, ClusterResponse Cluster, McpClient Client)> SetupAsync(IReadOnlyList<string>? scopes = null)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws, "tetst-" + Guid.NewGuid().ToString("N")[..6]);
        var token = (await CreateAsync(ws.Client, Request(workspaceIds: [ws.Id],
            scopes: scopes ?? [ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs]))).Value;
        var http = api.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, McpSetup.Route),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { [HeaderNames.Authorization] = $"Bearer {token}" },
        }, http, loggerFactory: null, ownsHttpClient: true);
        return (ws, cluster, await McpClient.CreateAsync(transport, cancellationToken: Ct));
    }

    private static async Task<(bool IsError, string Text)> CallAsync(McpClient client, string tool, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(tool, args, cancellationToken: Ct);
        return (result.IsError == true, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static Dictionary<string, object?> Args(TestWorkspace ws, ClusterResponse cluster, params (string Key, object? Value)[] more)
    {
        var args = new Dictionary<string, object?>
        {
            [ApplicationTools.WorkspaceArgument] = ws.Workspace.Slug,
            [ClusterTools.ClusterArgument] = cluster.Name,
        };
        foreach (var (key, value) in more) args[key] = value;
        return args;
    }

    private const string PodJson = """
        {"metadata":{"name":"__NAME__","namespace":"__NS__","uid":"uid-__NAME__"},
         "spec":{"containers":[{"name":"main","image":"busybox:1"}]},
         "status":{"phase":"Running"}}
        """;

    private const string SecretJson = """
        {"metadata":{"name":"db","namespace":"__NS__","uid":"uid-db","resourceVersion":"7",
           "annotations":{"__LAST__":"{\"data\":{\"P\":\"__VALUE__\"}}","team":"core"}},
         "type":"Opaque","data":{"P":"__VALUE__"}}
        """;

    private const string EventJson = """
        {"metadata":{"name":"__NAME__","namespace":"__NS__","uid":"uid-__NAME__","creationTimestamp":"__TIME__"},
         "type":"Warning","reason":"__REASON__","message":"m","lastTimestamp":"__TIME__",
         "involvedObject":{"kind":"Pod","name":"__OBJECT__","namespace":"__NS__"}}
        """;

    private void SeedPod(string ns, string name) =>
        api.Kube.Objects[$"/api/v1/namespaces/{ns}/pods/{name}"] =
            (JsonObject)JsonNode.Parse(PodJson.Replace("__NAME__", name).Replace("__NS__", ns))!;

    [Fact]
    public async Task ListClusters_ReturnsTheWorkspacesClusters()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;

        var (isError, text) = await CallAsync(client, ClusterTools.ListClustersName,
            new Dictionary<string, object?> { [ApplicationTools.WorkspaceArgument] = ws.Workspace.Slug });

        Assert.False(isError, text);
        var item = Assert.Single(JsonDocument.Parse(text).RootElement.EnumerateArray());
        Assert.Equal((cluster.Id, cluster.Name), (item.GetProperty("id").GetGuid(), item.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task ListResources_Pods_AllNamespaces_IncludesNonApplicationPods()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var pod = "coredns-" + Guid.NewGuid().ToString("N")[..6];
        SeedPod(SystemNs, pod);

        var (isError, text) = await CallAsync(client, ClusterTools.ListClusterResourcesName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.Pods), (ClusterTools.SearchArgument, pod)));

        Assert.False(isError, text);
        var list = JsonDocument.Parse(text).RootElement;
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal((pod, SystemNs), (item.GetProperty("meta").GetProperty("name").GetString(), item.GetProperty("meta").GetProperty("namespace").GetString()));
        Assert.Equal(ClusterKinds.Pods, list.GetProperty("kind").GetString());
    }

    /// <summary>Search also matches the namespace, and an object without one (a node) is searched by name.</summary>
    [Fact]
    public async Task ListResources_Search_MatchesNameOrNamespace()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var ns = Ns();
        SeedPod(ns, "by-namespace");

        var (podError, pods) = await CallAsync(client, ClusterTools.ListClusterResourcesName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.Pods), (ClusterTools.SearchArgument, ns.ToUpperInvariant())));
        var (nodeError, nodes) = await CallAsync(client, ClusterTools.ListClusterResourcesName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.Nodes), (ClusterTools.SearchArgument, "no-such-" + ns)));

        Assert.False(podError, pods);
        Assert.Equal("by-namespace", Assert.Single(JsonDocument.Parse(pods).RootElement.GetProperty("items").EnumerateArray())
            .GetProperty("meta").GetProperty("name").GetString());
        Assert.False(nodeError, nodes);
        Assert.Equal(0, JsonDocument.Parse(nodes).RootElement.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ListResources_NamespaceFilter_OnlyThatNamespace()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var (a, b) = (Ns(), Ns());
        SeedPod(a, "pod-a");
        SeedPod(b, "pod-b");

        var (isError, text) = await CallAsync(client, ClusterTools.ListClusterResourcesName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.Pods), (ClusterTools.NamespaceArgument, a)));

        Assert.False(isError, text);
        Assert.Equal(["pod-a"], JsonDocument.Parse(text).RootElement.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("meta").GetProperty("name").GetString()));
    }

    [Fact]
    public async Task ListResources_UnknownKind_IsToolErrorListingKinds()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;

        var (isError, text) = await CallAsync(client, ClusterTools.ListClusterResourcesName, Args(ws, cluster, (ClusterTools.KindArgument, "widgets")));

        Assert.True(isError);
        Assert.EndsWith(ClusterKinds.UnknownKindMessage("widgets"), text);
    }

    [Fact]
    public async Task ListResources_EveryKind_IsAccepted()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;

        foreach (var kind in ClusterKinds.All)
        {
            var (isError, text) = await CallAsync(client, ClusterTools.ListClusterResourcesName, Args(ws, cluster, (ClusterTools.KindArgument, kind)));
            Assert.False(isError, $"{kind}: {text}");
        }
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task GetResource_Secret_KeysOnly_NoValuesNoLastApplied()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var ns = Ns();
        api.Kube.Objects[$"/api/v1/namespaces/{ns}/secrets/db"] =
            (JsonObject)JsonNode.Parse(SecretJson.Replace("__NS__", ns).Replace("__LAST__", LastApplied).Replace("__VALUE__", SecretValue))!;

        var (isError, text) = await CallAsync(client, ClusterTools.GetClusterResourceName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.Secrets), (ClusterTools.NamespaceArgument, ns), (ClusterTools.NameArgument, "db")));

        Assert.False(isError, text);
        Assert.DoesNotContain(SecretValue, text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-value-99", text, StringComparison.Ordinal); // decoded form
        Assert.DoesNotContain(LastApplied, text, StringComparison.Ordinal);
        Assert.Contains("\"P\"", text);
        Assert.Contains("core", text);
    }

    [Fact]
    public void ClusterKinds_MatchTheCatalog()
    {
        // The MCP project may not reference TimeOps.Kubernetes; this keeps its copy of the slugs in step (ReplicaSets have
        // no list page).
        var catalog = TimeOps.Kubernetes.Resources.ResourceKinds.All.Select(k => k.Slug)
            .Where(slug => slug != TimeOps.Kubernetes.Resources.ResourceKinds.ReplicaSets).Order();
        Assert.Equal(catalog, ClusterKinds.All.Order());
    }

    [Theory]
    [InlineData("pod")]
    [InlineData("Pod")]
    [InlineData("PODS")]
    [InlineData(" po ")]
    public async Task ListResources_KindAliases_AreAccepted(string kind)
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;

        var (isError, text) = await CallAsync(client, ClusterTools.ListClusterResourcesName, Args(ws, cluster, (ClusterTools.KindArgument, kind)));

        Assert.False(isError, text);
        Assert.Equal(ClusterKinds.Pods, JsonDocument.Parse(text).RootElement.GetProperty("kind").GetString());
    }

    /// <summary>Nodes and namespaces live in no namespace: the argument may be left out.</summary>
    [Theory]
    [InlineData("node", "/api/v1/nodes/", "Node")]
    [InlineData("ns", "/api/v1/namespaces/", "Namespace")]
    public async Task GetResource_ClusterScopedKind_NeedsNoNamespace(string kind, string path, string kubeKind)
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var name = "obj-" + Guid.NewGuid().ToString("N")[..6];
        api.Kube.Objects[path + name] = new JsonObject
        {
            ["kind"] = kubeKind,
            ["metadata"] = new JsonObject { ["name"] = name, ["uid"] = "uid-" + name, ["resourceVersion"] = "1" },
            ["status"] = new JsonObject { ["phase"] = "Active" },
        };

        var (isError, text) = await CallAsync(client, ClusterTools.GetClusterResourceName,
            Args(ws, cluster, (ClusterTools.KindArgument, kind), (ClusterTools.NameArgument, name)));

        Assert.False(isError, text);
        Assert.Contains(name, text);
    }

    [Fact]
    public async Task GetResource_UnknownKind_IsToolErrorListingKinds()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;

        var (isError, text) = await CallAsync(client, ClusterTools.GetClusterResourceName,
            Args(ws, cluster, (ClusterTools.KindArgument, "widgets"), (ClusterTools.NameArgument, "x")));

        Assert.True(isError);
        Assert.EndsWith(ClusterKinds.UnknownKindMessage("widgets"), text);
    }

    [Fact]
    public async Task NamespacedKind_WithoutNamespace_IsToolErrorForAgents()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;

        var (detailError, detail) = await CallAsync(client, ClusterTools.GetClusterResourceName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.Pods), (ClusterTools.NameArgument, "x")));
        var (logsError, logs) = await CallAsync(client, ClusterTools.GetClusterPodLogsName,
            Args(ws, cluster, (ApplicationPodTools.PodArgument, "x"), (ClusterTools.NamespaceArgument, "")));

        Assert.True(detailError);
        Assert.EndsWith(ClusterTools.NamespaceRequiredMessage(ClusterKinds.Pods), detail);
        Assert.True(logsError);
        Assert.EndsWith(ClusterTools.NamespaceRequiredMessage(ClusterKinds.Pods), logs);
    }

    [Fact]
    public async Task ConfigMaps_ListShowsKeysOnly_DetailCutsLargeValues()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var ns = Ns();
        var big = new string('d', 100_000);
        api.Kube.Objects[$"/api/v1/namespaces/{ns}/configmaps/dash"] = new JsonObject
        {
            ["metadata"] = new JsonObject { ["name"] = "dash", ["namespace"] = ns, ["uid"] = "uid-dash", ["resourceVersion"] = "3" },
            ["data"] = new JsonObject { ["dashboard.json"] = big, ["small"] = "ok" },
        };

        var (listError, list) = await CallAsync(client, ClusterTools.ListClusterResourcesName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.ConfigMaps), (ClusterTools.NamespaceArgument, ns)));
        var (detailError, detail) = await CallAsync(client, ClusterTools.GetClusterResourceName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.ConfigMaps), (ClusterTools.NamespaceArgument, ns), (ClusterTools.NameArgument, "dash")));

        Assert.False(listError, list);
        Assert.DoesNotContain(big[..1000], list, StringComparison.Ordinal);
        Assert.Contains("dashboard.json", list);
        Assert.False(detailError, detail);
        Assert.True(detail.Length < 20_000, $"detail is {detail.Length} characters");
        Assert.Contains(ClusterTools.ValueCutMarker, detail);
        Assert.Contains("\"ok\"", detail);
    }

    [Fact]
    public async Task Cluster_NamesDifferingByCase_ExactWins_OtherwiseAmbiguous()
    {
        var (ws, _, client) = await SetupAsync();
        await using var __ = client;
        var lower = await ClusterRequests.CreateAsync(ws, "dup");
        await ClusterRequests.CreateAsync(ws, "DUP");

        var (exactError, exact) = await CallAsync(client, ClusterTools.ListClusterResourcesName, new Dictionary<string, object?>
        {
            [ApplicationTools.WorkspaceArgument] = ws.Workspace.Slug, [ClusterTools.ClusterArgument] = "dup", [ClusterTools.KindArgument] = ClusterKinds.Pods,
        });
        var (ambiguousError, ambiguous) = await CallAsync(client, ClusterTools.ListClusterResourcesName, new Dictionary<string, object?>
        {
            [ApplicationTools.WorkspaceArgument] = ws.Workspace.Slug, [ClusterTools.ClusterArgument] = "Dup", [ClusterTools.KindArgument] = ClusterKinds.Pods,
        });

        Assert.False(exactError, exact);
        Assert.True(ambiguousError);
        Assert.Contains(lower.Id.ToString(), ambiguous);
    }

    [Fact]
    public async Task ListEvents_FilterByObject_NewestFirst()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var ns = Ns();
        void Event(string name, string objectName, string reason, string time) =>
            api.Kube.Objects[$"/api/v1/namespaces/{ns}/events/{name}"] = (JsonObject)JsonNode.Parse(EventJson.Replace("__NAME__", name)
                .Replace("__NS__", ns).Replace("__TIME__", time).Replace("__REASON__", reason).Replace("__OBJECT__", objectName))!;
        Event("e1", "web-1", "BackOff", "2026-11-26T08:00:00Z");
        Event("e2", "web-1", "Pulled", "2026-11-26T09:00:00Z");
        Event("e3", "other", "Scheduled", "2026-11-26T10:00:00Z");

        var (isError, text) = await CallAsync(client, ClusterTools.ListClusterEventsName,
            Args(ws, cluster, (ClusterTools.NamespaceArgument, ns), (ClusterTools.ObjectArgument, "web-1")));

        Assert.False(isError, text);
        Assert.Equal(["Pulled", "BackOff"], JsonDocument.Parse(text).RootElement.GetProperty("items").EnumerateArray()
            .Select(e => e.GetProperty("reason").GetString()));

        var (listError, listed) = await CallAsync(client, ClusterTools.ListClusterResourcesName,
            Args(ws, cluster, (ClusterTools.KindArgument, ClusterKinds.Events), (ClusterTools.NamespaceArgument, ns)));
        Assert.False(listError, listed);
        Assert.Equal(["Scheduled", "Pulled", "BackOff"], JsonDocument.Parse(listed).RootElement.GetProperty("items").EnumerateArray()
            .Select(e => e.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task ClusterPodLogs_AnyPod()
    {
        var (ws, cluster, client) = await SetupAsync();
        await using var _ = client;
        var pod = "coredns-" + Guid.NewGuid().ToString("N")[..6];
        api.Kube.On("GET", $"/api/v1/namespaces/{SystemNs}/pods/{pod}/log", _ => (HttpStatusCode.OK, LogLine + "\n"));

        var (isError, text) = await CallAsync(client, ClusterTools.GetClusterPodLogsName,
            Args(ws, cluster, (ClusterTools.NamespaceArgument, SystemNs), (ApplicationPodTools.PodArgument, pod),
                (ApplicationPodTools.ContainerArgument, "coredns"), (ApplicationPodTools.TailLinesArgument, 20)));

        Assert.False(isError, text);
        Assert.Equal(LogLine + "\n", text);
        Assert.Contains(api.Kube.Requests, r => r.PathAndQuery.StartsWith($"/api/v1/namespaces/{SystemNs}/pods/{pod}/log", StringComparison.Ordinal)
                                                && r.PathAndQuery.Contains("container=coredns") && r.PathAndQuery.Contains("tailLines=20"));
        Assert.DoesNotContain(api.Logs.Entries, e => e.Contains(LogLine, StringComparison.Ordinal));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ClusterPodLogs_WithoutLogsScope_IsToolError()
    {
        var (ws, cluster, client) = await SetupAsync([ApiTokenScopes.McpRead]);
        await using var _ = client;

        var (isError, text) = await CallAsync(client, ClusterTools.GetClusterPodLogsName,
            Args(ws, cluster, (ClusterTools.NamespaceArgument, SystemNs), (ApplicationPodTools.PodArgument, "x")));

        Assert.True(isError);
        Assert.EndsWith(McpCaller.MissingScopeMessage(ApiTokenScopes.McpLogs), text);
    }

    [Fact]
    public async Task UnknownCluster_IsToolError()
    {
        var (ws, _, client) = await SetupAsync();
        await using var __ = client;

        var (isError, text) = await CallAsync(client, ClusterTools.ListClusterResourcesName, new Dictionary<string, object?>
        {
            [ApplicationTools.WorkspaceArgument] = ws.Workspace.Slug, [ClusterTools.ClusterArgument] = "nope",
            [ClusterTools.KindArgument] = ClusterKinds.Pods,
        });

        Assert.True(isError);
        Assert.EndsWith(ClusterLookup.NotFoundMessage("nope"), text);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ClusterOfAnotherWorkspace_IsNotFound()
    {
        var (ws, _, client) = await SetupAsync();
        await using var __ = client;
        var other = await TestWorkspace.CreateAsync(api);
        var foreign = await ClusterRequests.CreateAsync(other, "foreign-" + Guid.NewGuid().ToString("N")[..6]);

        var (isError, text) = await CallAsync(client, ClusterTools.ListClusterResourcesName, new Dictionary<string, object?>
        {
            [ApplicationTools.WorkspaceArgument] = ws.Workspace.Slug, [ClusterTools.ClusterArgument] = foreign.Id.ToString(),
            [ClusterTools.KindArgument] = ClusterKinds.Pods,
        });

        Assert.True(isError);
        Assert.EndsWith(ClusterLookup.NotFoundMessage(foreign.Id.ToString()), text);
    }
}
