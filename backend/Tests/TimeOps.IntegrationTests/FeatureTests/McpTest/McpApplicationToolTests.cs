using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.EnvironmentTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Mcp;
using TimeOps.Mcp.Tools;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ApiTokenTest.ApiTokenRequests;
using AppRunMode = TimeOps.Contracts.Apps.AppRunMode;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.McpTest;

/// <summary>Application, pod and log tools through the MCP SDK client, against the stub Kubernetes API.</summary>
public sealed class McpApplicationToolTests(McpApplicationToolTests.McpClusterApiFactory api)
    : IClassFixture<McpApplicationToolTests.McpClusterApiFactory>
{
    private const string SecretValue = "mcp-tree-secret-41";
    private const string PodName = "web-586f-x";
    private const string LogLine = "panic: database unreachable 9b1c";

    private const string AppYaml = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web }
        spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx:1.27 } ] } } }
        ---
        apiVersion: v1
        kind: Secret
        metadata: { name: db }
        stringData: { P: "${{ secrets.DB_PASSWORD }}" }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..10];

    private sealed record Applied(TestWorkspace Ws, AppResponse App, string Ns, Guid ClusterId);

    /// <summary>An applied application "web" whose Deployment has a crash-looping Pod (restarts 5).</summary>
    private async Task<Applied> AppliedAsync(TestWorkspace? ws = null, string? ns = null, Guid? clusterId = null)
    {
        if (ws is null)
        {
            ws = await TestWorkspace.CreateAsync(api);
            await SecretRequests.CreateAsync(ws, "DB_PASSWORD", SecretValue);
        }
        clusterId ??= (await ClusterRequests.CreateAsync(ws)).Id;
        ns ??= Ns();
        api.Kube.StatusAfterApply[$"/apis/apps/v1/namespaces/{ns}/deployments/web"] = new JsonObject
        {
            ["observedGeneration"] = 1000, ["replicas"] = 1, ["updatedReplicas"] = 1, ["availableReplicas"] = 1, ["readyReplicas"] = 1,
        };
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(clusterId.Value, "web", ns, AppSourceType.Yaml, null, null, null, null,
            AppYaml, false, false, null));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        SeedCrashingPod(ns);
        return new Applied(ws, app, ns, clusterId.Value);
    }

    private const string ReplicaSetJson = """
        {"metadata":{"name":"web-586f","namespace":"__NS__","uid":"rs-__NS__","ownerReferences":[{"uid":"__OWNER__"}]},
         "spec":{"replicas":1},"status":{"readyReplicas":0}}
        """;

    /// <summary>Two containers; "web" crash-loops (restarts 5), "proxy" runs.</summary>
    private const string PodJson = """
        {"metadata":{"name":"__POD__","namespace":"__NS__","uid":"pod-__NS__","ownerReferences":[{"uid":"rs-__NS__"}]},
         "spec":{"initContainers":[{"name":"migrate","image":"migrate:1"}],
                 "containers":[{"name":"web","image":"nginx:1.27"},{"name":"proxy","image":"envoy:1.30"}]},
         "status":{"phase":"Running","containerStatuses":[
           {"name":"web","ready":false,"restartCount":5,"state":{"waiting":{"reason":"CrashLoopBackOff"}}},
           {"name":"proxy","ready":true,"restartCount":0,"state":{"running":{}}}]}}
        """;

    private void SeedCrashingPod(string ns)
    {
        var deploymentUid = (string)api.Kube.Objects[$"/apis/apps/v1/namespaces/{ns}/deployments/web"]["metadata"]!["uid"]!;
        api.Kube.Objects[$"/apis/apps/v1/namespaces/{ns}/replicasets/web-586f"] =
            (JsonObject)JsonNode.Parse(ReplicaSetJson.Replace("__NS__", ns).Replace("__OWNER__", deploymentUid))!;
        api.Kube.Objects[$"/api/v1/namespaces/{ns}/pods/{PodName}"] =
            (JsonObject)JsonNode.Parse(PodJson.Replace("__NS__", ns).Replace("__POD__", PodName))!;
    }

    private async Task<McpClient> ConnectAsync(TestWorkspace ws, IReadOnlyList<string>? scopes = null)
    {
        var token = (await CreateAsync(ws.Client, Request(workspaceIds: [ws.Id],
            scopes: scopes ?? [ApiTokenScopes.McpRead, ApiTokenScopes.McpLogs]))).Value;
        var http = api.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, McpSetup.Route),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { [HeaderNames.Authorization] = $"Bearer {token}" },
        }, http, loggerFactory: null, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: Ct);
    }

    private static async Task<(bool IsError, string Text)> CallAsync(McpClient client, string tool, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(tool, args, cancellationToken: Ct);
        return (result.IsError == true, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static Dictionary<string, object?> Args(TestWorkspace ws, params (string Key, object? Value)[] more)
    {
        var args = new Dictionary<string, object?> { [ApplicationTools.WorkspaceArgument] = ws.Workspace.Slug };
        foreach (var (key, value) in more) args[key] = value;
        return args;
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public async Task ListApplications_ReturnsTheWorkspacesApps()
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.ListApplicationsName, Args(applied.Ws));

        Assert.False(isError, text);
        var list = Json(text);
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(("web", applied.Ns, applied.App.Id), (item.GetProperty("name").GetString(), item.GetProperty("namespace").GetString(),
            item.GetProperty("id").GetGuid()));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ListApplications_WorkspaceNotInToken_IsToolError()
    {
        var applied = await AppliedAsync();
        var other = await TestWorkspace.CreateAsync(api);
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.ListApplicationsName, Args(other));

        Assert.True(isError);
        Assert.EndsWith(McpCaller.WorkspaceNotFoundMessage(other.Workspace.Slug), text); // the SDK prefixes the tool name
    }

    [Fact]
    public async Task GetStatus_ByName_ReturnsHealthObjectsAndLastRun()
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.GetApplicationStatusName,
            Args(applied.Ws, (ApplicationTools.ApplicationArgument, "web")));

        Assert.False(isError, text);
        var status = Json(text);
        Assert.Equal("healthy", status.GetProperty("health").GetString()); // from the managed objects; the Deployment is ready
        var pod = status.GetProperty("objects").EnumerateArray().Single(o => o.GetProperty("kind").GetString() == "Pod");
        Assert.Equal((PodName, "degraded", "CrashLoopBackOff", 5), (pod.GetProperty("name").GetString(), pod.GetProperty("health").GetString(),
            pod.GetProperty("status").GetString(), pod.GetProperty("restarts").GetInt32()));
        var lastRun = status.GetProperty("lastRun");
        Assert.Equal(("apply", "succeeded"), (lastRun.GetProperty("mode").GetString(), lastRun.GetProperty("status").GetString()));
        Assert.DoesNotContain(SecretValue, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetStatus_AmbiguousName_ListsMatches_ThenIdWorks()
    {
        var first = await AppliedAsync();
        var second = await AppliedAsync(first.Ws, clusterId: first.ClusterId);
        await using var client = await ConnectAsync(first.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.GetApplicationStatusName,
            Args(first.Ws, (ApplicationTools.ApplicationArgument, "web")));

        Assert.True(isError);
        Assert.Contains(first.App.Id.ToString(), text);
        Assert.Contains(second.App.Id.ToString(), text);
        Assert.Contains(second.Ns, text);

        var (byIdError, byId) = await CallAsync(client, ApplicationTools.GetApplicationStatusName,
            Args(first.Ws, (ApplicationTools.ApplicationArgument, second.App.Id.ToString())));
        Assert.False(byIdError, byId);
        Assert.Equal(second.Ns, Json(byId).GetProperty("application").GetProperty("namespace").GetString());
    }

    [Fact]
    public async Task GetStatus_UnknownApplication_IsToolError()
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.GetApplicationStatusName,
            Args(applied.Ws, (ApplicationTools.ApplicationArgument, "nope")));

        Assert.True(isError);
        Assert.EndsWith(AppLookup.NotFoundMessage("nope"), text);
    }

    [Fact]
    public async Task GetStatus_ClusterFails_IsToolError()
    {
        var applied = await AppliedAsync();
        api.Kube.On("GET", $"/apis/apps/v1/namespaces/{applied.Ns}/deployments/web", _ => (HttpStatusCode.ServiceUnavailable, "down"));
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.GetApplicationStatusName,
            Args(applied.Ws, (ApplicationTools.ApplicationArgument, "web")));

        Assert.True(isError, text);
        Assert.DoesNotContain("   at ", text, StringComparison.Ordinal); // a message, never a stack trace
    }

    private static Dictionary<string, object?> LogArgs(Applied applied, string pod = PodName, params (string Key, object? Value)[] more) =>
        Args(applied.Ws, [(ApplicationTools.ApplicationArgument, "web"), (ApplicationPodTools.PodArgument, pod), .. more]);

    private void StubLog(Applied applied, string text) =>
        api.Kube.On("GET", $"/api/v1/namespaces/{applied.Ns}/pods/{PodName}/log", _ => (HttpStatusCode.OK, text));

    [Fact]
    public async Task ListPods_ReturnsTheApplicationsPods()
    {
        var applied = await AppliedAsync();
        await AppliedAsync(applied.Ws, clusterId: applied.ClusterId); // another "web" with its own pod: not listed
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.ListApplicationPodsName,
            Args(applied.Ws, (ApplicationTools.ApplicationArgument, applied.App.Id.ToString())));

        Assert.False(isError, text);
        var pod = Assert.Single(Json(text).EnumerateArray());
        Assert.Equal((PodName, "CrashLoopBackOff", 5, "degraded"), (pod.GetProperty("name").GetString(), pod.GetProperty("status").GetString(),
            pod.GetProperty("restarts").GetInt32(), pod.GetProperty("health").GetString()));
        Assert.Equal(["web", "proxy"], pod.GetProperty("containers").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(["migrate"], pod.GetProperty("initContainers").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task PodLogs_ReturnsTail_WithPreviousAndContainer()
    {
        var applied = await AppliedAsync();
        StubLog(applied, LogLine + "\n");
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName,
            LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, "web"), (ApplicationPodTools.TailLinesArgument, 50), (ApplicationPodTools.PreviousArgument, true)]));

        Assert.False(isError, text);
        Assert.Equal(LogLine + "\n", text);
        var request = Assert.Single(api.Kube.Requests, r => r.PathAndQuery.StartsWith($"/api/v1/namespaces/{applied.Ns}/pods/{PodName}/log", StringComparison.Ordinal));
        Assert.Contains("tailLines=50", request.PathAndQuery);
        Assert.Contains("previous=true", request.PathAndQuery);
        Assert.Contains("container=web", request.PathAndQuery);
        Assert.DoesNotContain(api.Logs.Entries, e => e.Contains(LogLine, StringComparison.Ordinal));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task PodLogs_PodNotInApplication_IsToolError_ListingPods()
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied, "coredns-123"));

        Assert.True(isError);
        Assert.EndsWith(ApplicationPodTools.PodNotInApplicationMessage("coredns-123", "web", [PodName]), text);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task PodLogs_WithoutLogsScope_IsToolError_ReadToolsStillWork()
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws, [ApiTokenScopes.McpRead]);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied));
        var (listError, _) = await CallAsync(client, ApplicationPodTools.ListApplicationPodsName, Args(applied.Ws, (ApplicationTools.ApplicationArgument, "web")));

        Assert.True(isError);
        Assert.EndsWith(McpCaller.MissingScopeMessage(ApiTokenScopes.McpLogs), text);
        Assert.False(listError);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(ApplicationPodTools.MaxTailLines + 1)]
    public async Task PodLogs_TailOutOfRange_IsToolError(int tailLines)
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied, more: [(ApplicationPodTools.TailLinesArgument, tailLines)]));

        Assert.True(isError);
        Assert.EndsWith(ApplicationPodTools.TailLinesMessage, text);
    }

    [Fact]
    public async Task PodLogs_HugeOutput_IsCutTo64KiB_KeepingTheEnd()
    {
        var applied = await AppliedAsync();
        var huge = string.Concat(Enumerable.Range(0, 5000).Select(i => $"line {i:D5} {new string('x', 40)}\n")) + LogLine + "\n";
        StubLog(applied, huge);
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName,
            LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, "web"), (ApplicationPodTools.TailLinesArgument, ApplicationPodTools.MaxTailLines)]));

        Assert.False(isError);
        Assert.StartsWith(ApplicationPodTools.CutLine, text);
        Assert.EndsWith(LogLine + "\n", text);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(text) <= ApplicationPodTools.MaxOutputBytes + ApplicationPodTools.CutLine.Length + 1);
    }

    [Fact]
    public async Task PodLogs_ClusterFails_IsToolError()
    {
        var applied = await AppliedAsync();
        api.Kube.On("GET", $"/api/v1/namespaces/{applied.Ns}/pods/{PodName}/log", _ => (HttpStatusCode.ServiceUnavailable, "down"));
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, _) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, "web")]));

        Assert.True(isError);
    }

    [Fact]
    public async Task GetStatus_NameInAnyCase_Works()
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.GetApplicationStatusName,
            Args(applied.Ws, (ApplicationTools.ApplicationArgument, "WEB")));

        Assert.False(isError, text);
    }

    [Fact]
    public async Task GetStatus_AmbiguousName_BeyondFirstHundredSearchHits_StillAmbiguous()
    {
        var first = await AppliedAsync();
        // 101 applications whose names contain "web" and sort before it: a paged search would never reach both "web"s.
        for (var i = 0; i <= Paging.MaxPageSize; i++)
            await AppTests.CreateAsync(first.Ws, new CreateAppRequest(first.ClusterId, $"a-web-{i:D3}", first.Ns, AppSourceType.Yaml, null, null,
                null, null, AppYaml, false, false, null));
        var second = await AppliedAsync(first.Ws, clusterId: first.ClusterId);
        await using var client = await ConnectAsync(first.Ws);

        var (isError, text) = await CallAsync(client, ApplicationTools.GetApplicationStatusName,
            Args(first.Ws, (ApplicationTools.ApplicationArgument, "web")));

        Assert.True(isError, text);
        Assert.Contains(first.App.Id.ToString(), text);
        Assert.Contains(second.App.Id.ToString(), text);
    }

    [Fact]
    public async Task PodLogs_InitContainer_IsReadable()
    {
        var applied = await AppliedAsync();
        StubLog(applied, LogLine + "\n");
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, "migrate")]));

        Assert.False(isError, text);
        Assert.Contains(api.Kube.Requests, r => r.PathAndQuery.Contains("container=migrate", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nope")]
    public async Task PodLogs_SeveralContainers_MissingOrUnknownContainer_IsToolErrorListingThem(string? container)
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, container)]));

        Assert.True(isError);
        Assert.EndsWith(ApplicationPodTools.ChooseContainerMessage(PodName, ["web", "proxy"], ["migrate"]), text);
    }

    [Fact]
    public async Task PodLogs_PodInAnotherNamespaceOfTheApp_ReadsThere()
    {
        // A chart may put objects outside the application's namespace: the Deployment "web" lives in `other`.
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var (appNs, other) = (Ns(), Ns());
        api.Kube.StatusAfterApply[$"/apis/apps/v1/namespaces/{other}/deployments/web"] = new JsonObject
        {
            ["observedGeneration"] = 1000, ["replicas"] = 1, ["updatedReplicas"] = 1, ["availableReplicas"] = 1, ["readyReplicas"] = 1,
        };
        var yaml = $$"""
            apiVersion: apps/v1
            kind: Deployment
            metadata: { name: web, namespace: {{other}} }
            spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx:1.27 } ] } } }
            """;
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", appNs, AppSourceType.Yaml, null, null, null, null,
            yaml, false, false, null));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        SeedCrashingPod(other);
        api.Kube.On("GET", $"/api/v1/namespaces/{other}/pods/{PodName}/log", _ => (HttpStatusCode.OK, LogLine + "\n"));
        await using var client = await ConnectAsync(ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName,
            Args(ws, (ApplicationTools.ApplicationArgument, "web"), (ApplicationPodTools.PodArgument, PodName), (ApplicationPodTools.ContainerArgument, "web")));

        Assert.False(isError, text);
        Assert.Equal(LogLine + "\n", text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(ApplicationPodTools.MaxSinceMinutes + 1)]
    public async Task PodLogs_SinceOutOfRange_IsToolError(int sinceMinutes)
    {
        var applied = await AppliedAsync();
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName,
            LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, "web"), (ApplicationPodTools.SinceMinutesArgument, sinceMinutes)]));

        Assert.True(isError);
        Assert.EndsWith(ApplicationPodTools.SinceMinutesMessage, text);
    }

    [Fact]
    public async Task PodLogs_SinceMinutes_IsSentAsSeconds()
    {
        var applied = await AppliedAsync();
        StubLog(applied, LogLine + "\n");
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName,
            LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, "web"), (ApplicationPodTools.SinceMinutesArgument, 5)]));

        Assert.False(isError, text);
        Assert.Contains(api.Kube.Requests, r => r.PathAndQuery.StartsWith($"/api/v1/namespaces/{applied.Ns}/pods/{PodName}/log", StringComparison.Ordinal)
                                                && r.PathAndQuery.Contains("sinceSeconds=300", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PodLogs_OneHugeLine_KeepsItsEnd()
    {
        var applied = await AppliedAsync();
        StubLog(applied, new string('x', ApplicationPodTools.MaxOutputBytes) + LogLine);
        await using var client = await ConnectAsync(applied.Ws);

        var (isError, text) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName,
            LogArgs(applied, more: [(ApplicationPodTools.ContainerArgument, "web")]));

        Assert.False(isError, text);
        Assert.StartsWith(ApplicationPodTools.CutLine, text);
        Assert.EndsWith(LogLine, text);
    }

    [Fact]
    public async Task PodLogs_SeveralContainersWithoutInit_ListsThemOnly_NoPodLeft_SaysSo()
    {
        var applied = await AppliedAsync();
        var podPath = $"/api/v1/namespaces/{applied.Ns}/pods/{PodName}";
        ((JsonObject)api.Kube.Objects[podPath]["spec"]!).Remove("initContainers");
        await using var client = await ConnectAsync(applied.Ws);

        var (_, choose) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied));
        Assert.EndsWith(ApplicationPodTools.ChooseContainerMessage(PodName, ["web", "proxy"], []), choose);
        Assert.DoesNotContain("init containers", choose, StringComparison.Ordinal);

        Assert.True(api.Kube.Objects.Remove(podPath));
        var (isError, gone) = await CallAsync(client, ApplicationPodTools.GetApplicationPodLogsName, LogArgs(applied));
        Assert.True(isError);
        Assert.EndsWith("The application has no pods right now.", gone);
    }

    [Fact]
    public async Task ListAndStatus_ShowTheEnvironmentOfTheApplication()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var clusterId = (await ClusterRequests.CreateAsync(ws)).Id;
        var environment = await EnvironmentRequests.CreateAsync(ws, EnvironmentRequests.Create("staging"));
        await AppTests.CreateAsync(ws, new CreateAppRequest(clusterId, "web", Ns(), AppSourceType.Yaml, null, null, null, null,
            "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: web }\n", false, false, null, EnvironmentId: environment.Id));
        await using var client = await ConnectAsync(ws);

        var (listError, list) = await CallAsync(client, ApplicationTools.ListApplicationsName, Args(ws));
        var (statusError, status) = await CallAsync(client, ApplicationTools.GetApplicationStatusName, Args(ws, (ApplicationTools.ApplicationArgument, "web")));

        Assert.False(listError, list);
        Assert.Equal("staging", Assert.Single(Json(list).GetProperty("items").EnumerateArray()).GetProperty("environment").GetString());
        Assert.False(statusError, status);
        Assert.Equal("staging", Json(status).GetProperty("application").GetProperty("environment").GetString());
        Assert.False(Json(status).TryGetProperty("lastRun", out var lastRun) && lastRun.ValueKind != JsonValueKind.Null); // never applied
    }

    /// <summary>MCP on, stub Kubernetes API (the committed appsettings.json may set Mcp either way).</summary>
    public sealed class McpClusterApiFactory : ClusterApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(McpOptions.SectionName + ":" + nameof(McpOptions.Enabled), bool.TrueString);
            // Tool calls never fail authentication here; keep the limiter out of the way.
            builder.UseSetting(McpOptions.SectionName + ":" + nameof(McpOptions.FailedAuthPerMinute), McpOptions.MaxFailedAuthPerMinute.ToString());
        }
    }
}
