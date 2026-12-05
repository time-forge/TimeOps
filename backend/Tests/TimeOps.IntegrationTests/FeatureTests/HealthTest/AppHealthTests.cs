using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Workers;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Health;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.AppTest;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using DomainKind = TimeOps.Domains.Entities.AppHealthKind;

namespace TimeOps.IntegrationTests.FeatureTests.HealthTest;

/// <summary>Application health recorded by every check, the background round and <c>GET …/app-health</c> (spec 2026-12-05-app-health-monitoring-design).</summary>
public sealed class AppHealthTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Kind = "cluster_application";
    private const string AppYaml = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web }
        spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx:1.27 } ] } } }
        """;

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<(TestWorkspace Ws, AppResponse App, string Ns, Guid ClusterId)> AppliedAsync(TestWorkspace? existing = null)
    {
        var ws = existing ?? await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws, "c-" + Guid.NewGuid().ToString("N")[..6]);
        var ns = Ns();
        api.Kube.StatusAfterApply[$"/apis/apps/v1/namespaces/{ns}/deployments/web"] = new JsonObject
        {
            ["observedGeneration"] = 1000, ["replicas"] = 1, ["updatedReplicas"] = 1, ["availableReplicas"] = 1, ["readyReplicas"] = 1,
        };
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", ns, AppSourceType.Yaml, null, null, null, null, AppYaml,
            false, false, null));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Apply)).Run.Status);
        return (ws, app, ns, cluster.Id);
    }

    /// <summary>A pod of the Deployment (through a ReplicaSet), with the given status.</summary>
    private void SeedPod(string ns, string status)
    {
        var deploymentUid = (string)api.Kube.Objects[$"/apis/apps/v1/namespaces/{ns}/deployments/web"]["metadata"]!["uid"]!;
        api.Kube.Objects[$"/apis/apps/v1/namespaces/{ns}/replicasets/web-1"] = (JsonObject)JsonNode.Parse($$$"""
            {"metadata":{"name":"web-1","namespace":"{{{ns}}}","uid":"rs-{{{ns}}}","ownerReferences":[{"uid":"{{{deploymentUid}}}"}]},
             "spec":{"replicas":1},"status":{"readyReplicas":1}}
            """)!;
        api.Kube.Objects[$"/api/v1/namespaces/{ns}/pods/web-1-x"] = (JsonObject)JsonNode.Parse($$$"""
            {"metadata":{"name":"web-1-x","namespace":"{{{ns}}}","uid":"pod-{{{ns}}}","ownerReferences":[{"uid":"rs-{{{ns}}}"}]},
             "spec":{"containers":[{"name":"web","image":"nginx:1.27"}]},"status":{{{status}}}}
            """)!;
    }

    private static async Task CheckAsync(TestWorkspace ws, Guid appId) =>
        await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{appId}/resources"), Ct);

    private static async Task<List<AppHealthResponse>> HealthAsync(TestWorkspace ws, string query = "") =>
        await ApiAssert.Success<List<AppHealthResponse>>(await ws.Client.GetAsync(ws.Url(AppHealthEndpoints.Group) + query, Ct));

    private const string Crashing = """{"phase":"Running","containerStatuses":[{"name":"web","ready":false,"state":{"waiting":{"reason":"CrashLoopBackOff"}}}]}""";
    private const string Running = """{"phase":"Running","containerStatuses":[{"name":"web","ready":true,"state":{"running":{}}}]}""";

    [Fact]
    public async Task PageCheck_RecordsHealthy_ThenPodFailing_CountsFailures_ThenRecovers()
    {
        var (ws, app, ns, clusterId) = await AppliedAsync();

        await CheckAsync(ws, app.Id);
        var healthy = Assert.Single(await HealthAsync(ws, $"?kind={Kind}"));
        Assert.Equal((AppHealthKind.ClusterApplication, app.Id, AppHealthState.Healthy, AppHealthReason.Ok),
            (healthy.Kind, healthy.AppId, healthy.State, healthy.Reason));
        Assert.Equal((clusterId, ns), (healthy.Metadata!.ClusterId, healthy.Metadata.Namespace));

        SeedPod(ns, Crashing);
        await CheckAsync(ws, app.Id);
        await CheckAsync(ws, app.Id);
        var failing = Assert.Single(await HealthAsync(ws));
        Assert.Equal((AppHealthState.Degraded, AppHealthReason.PodFailing, 2), (failing.State, failing.Reason, failing.ConsecutiveFailures));
        Assert.Contains("CrashLoopBackOff", failing.Message);
        Assert.Contains($"Pod/{ns}/web-1-x: CrashLoopBackOff", failing.Metadata!.Objects);
        Assert.True(failing.ChangedAt < failing.CheckedAt); // the second degraded check did not move it

        SeedPod(ns, Running);
        await CheckAsync(ws, app.Id);
        var recovered = Assert.Single(await HealthAsync(ws));
        Assert.Equal((AppHealthState.Healthy, 0), (recovered.State, recovered.ConsecutiveFailures));
        Assert.True(recovered.ChangedAt > failing.ChangedAt);
    }

    [Fact]
    public async Task UnreachableCluster_IsUnknown_ClusterUnreachable()
    {
        var (ws, applied, _, _) = await AppliedAsync();
        var down = await ClusterRequests.ImportAsync(ws, "down", $"https://{ClusterApiFactory.UnreachableApiPrefix}.example:6443");
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(down.Id, "web2", Ns(), AppSourceType.Yaml, null, null, null, null, AppYaml,
            false, false, null));
        using (var scope = api.Services.CreateScope())
        {
            // Deployed earlier, the cluster went away since: give it the applied app's inventory.
            var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
            var source = (await apps.FindAsync(ws.Id, applied.Id, Ct))!;
            (await apps.FindAsync(ws.Id, app.Id, Ct))!.RecordInventory(source.InventoryJson, source.InventoryCount);
            await apps.SaveChangesAsync(Ct);
        }

        await CheckAsync(ws, app.Id);

        var record = Assert.Single(await HealthAsync(ws, $"?appIds={app.Id}"));
        Assert.Equal((AppHealthState.Unknown, AppHealthReason.ClusterUnreachable, 1), (record.State, record.Reason, record.ConsecutiveFailures));
    }

    [Fact]
    public async Task NeverApplied_IsNotDeployed_AndDeletingTheAppRemovesItsRecord()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "draft", Ns(), AppSourceType.Yaml, null, null, null, null, AppYaml,
            false, false, null));

        await CheckAsync(ws, app.Id);
        Assert.Equal(AppHealthState.NotDeployed, Assert.Single(await HealthAsync(ws)).State);

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ws.Url($"{AppEndpoints.Group}/{app.Id}"), Ct)).StatusCode);
        Assert.Empty(await HealthAsync(ws));
    }

    [Fact]
    public async Task BackgroundRound_ChecksDeployedApps_PrunesDeletedOnes_KeepsNotDeployed()
    {
        var (ws, app, _, _) = await AppliedAsync();
        var gone = Guid.NewGuid();
        using (var scope = api.Services.CreateScope())
        {
            var records = scope.ServiceProvider.GetRequiredService<IAppHealthRepository>();
            Assert.True(await records.TryAddAsync(new TimeOps.Domains.Entities.AppHealthRecord(ws.Id, DomainKind.ClusterApplication, gone,
                DateTime.UtcNow), Ct));
        }
        // An application never applied, checked by its page: its "not deployed" record stays (the app exists).
        var cluster = await ClusterRequests.CreateAsync(ws, "draft-cluster");
        var draft = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "draft", Ns(), AppSourceType.Yaml, null, null, null, null,
            AppYaml, false, false, null));
        await CheckAsync(ws, draft.Id);
        var worker = ActivatorUtilities.CreateInstance<ClusterAppHealthWorker>(api.Services);

        await worker.RunRoundAsync(Ct);

        var health = await HealthAsync(ws);
        Assert.Equal(2, health.Count); // the deleted one is gone
        Assert.Equal(AppHealthState.Healthy, health.Single(r => r.AppId == app.Id).State);
        Assert.Equal(AppHealthState.NotDeployed, health.Single(r => r.AppId == draft.Id).State);
    }

    [Fact]
    public async Task List_FiltersByKindAndIds_IsWorkspaceScoped_AndValidates()
    {
        var (ws, app, _, _) = await AppliedAsync();
        var (other, otherApp, _, _) = await AppliedAsync();
        await CheckAsync(ws, app.Id);
        await CheckAsync(other, otherApp.Id);

        Assert.Equal([app.Id], (await HealthAsync(ws)).Select(h => h.AppId));
        Assert.Empty(await HealthAsync(ws, "?kind=docker_application"));
        Assert.Empty(await HealthAsync(ws, $"?appIds={otherApp.Id}"));
        await ApiAssert.Error(await ws.Client.GetAsync(ws.Url(AppHealthEndpoints.Group) + "?kind=pods", Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        var tooMany = string.Concat(Enumerable.Range(0, AppHealthListRequest.MaxAppIds + 1).Select(i => $"&appIds={Guid.NewGuid()}"));
        await ApiAssert.Error(await ws.Client.GetAsync(ws.Url(AppHealthEndpoints.Group) + "?" + tooMany[1..], Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.GetAsync($"/api/v1/workspaces/{Guid.NewGuid()}{AppHealthEndpoints.Group}", Ct), HttpStatusCode.NotFound,
            WorkspaceErrors.Codes.NotFound);
    }
}
