using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Manifests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class ApplierPlanTests
{
    internal static readonly Guid AppId = Guid.Parse("0197a000-0000-7000-8000-000000000001");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal const string DeploymentPath = "/apis/apps/v1/namespaces/apps/deployments/web";
    internal const string SecretPath = "/api/v1/namespaces/apps/secrets/db";

    internal static ApplyOptions Options(bool adopt = false, bool overwrite = false) =>
        new(AppId, 2, "apps", adopt, overwrite, TimeSpan.FromSeconds(30));

    internal static string Deployment(string image = "nginx:1", string? labels = null) => $$"""
        apiVersion: apps/v1
        kind: Deployment
        metadata:
          name: web
          {{labels ?? ""}}
        spec:
          replicas: 1
          template:
            spec:
              containers:
                - name: web
                  image: {{image}}
        """;

    internal static string Owned => $"labels: {{ timeops.io/app: \"{AppId}\" }}\n  annotations: {{ timeops.io/revision: \"1\" }}";

    internal static string Secret(string password, string? labels = null) => $$"""
        apiVersion: v1
        kind: Secret
        metadata:
          name: db
          {{labels ?? ""}}
        data:
          password: {{password}}
        """;

    internal static IReadOnlyList<Manifest> Render(params string[] yaml) => [.. yaml.SelectMany(ManifestParser.Parse)];

    private static readonly ServerSideApplier Applier = new(new SteppingTime(), TimeSpan.FromMilliseconds(1));

    private static async Task<(ApplyOutcome Outcome, StubKubernetesApi Api, RecordingReporter Reporter)> PlanAsync(
        StubKubernetesApi api, IReadOnlyList<Manifest> render, ApplyOptions? options = null, IReadOnlyList<InventoryItem>? previous = null)
    {
        await using var session = api.Session();
        var reporter = new RecordingReporter();
        var outcome = await Applier.PlanAsync(session, render, previous ?? [], options ?? Options(), reporter, Ct);
        return (outcome, api, reporter);
    }

    private static StubKubernetesApi Api() => new StubKubernetesApi().WithDiscovery().WithNamespace("apps");

    [Fact]
    public async Task Plan_Missing_IsCreate()
    {
        var (outcome, api, _) = await PlanAsync(Api(), Render(Deployment()));

        Assert.True(outcome.Succeeded);
        var result = Assert.Single(outcome.Results);
        Assert.Equal(ObjectAction.Create, result.Action);
        Assert.Equal("apps/Deployment/apps/web", result.Key);
        var patch = Assert.Single(api.Requests, r => r.Method == "PATCH");
        Assert.StartsWith(DeploymentPath + "?", patch.PathAndQuery, StringComparison.Ordinal);
        Assert.Contains("dryRun=All", patch.PathAndQuery, StringComparison.Ordinal);
        Assert.Contains("fieldManager=timeops", patch.PathAndQuery, StringComparison.Ordinal);
        Assert.Contains("force=true", patch.PathAndQuery, StringComparison.Ordinal);
        Assert.Equal("application/apply-patch+yaml", patch.ContentType);
        Assert.Contains($"\"timeops.io/app\":\"{AppId}\"", patch.Body, StringComparison.Ordinal);
        Assert.Contains("\"timeops.io/revision\":\"2\"", patch.Body, StringComparison.Ordinal);
        Assert.Contains("\"namespace\":\"apps\"", patch.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_SameObject_IsUnchanged()
    {
        var api = Api().Put(DeploymentPath, Deployment(labels: Owned) + "\nstatus: { readyReplicas: 1 }");

        var (outcome, _, _) = await PlanAsync(api, Render(Deployment()));

        Assert.Equal(ObjectAction.Unchanged, Assert.Single(outcome.Results).Action);
    }

    [Fact]
    public async Task Plan_ChangedImage_ListsPath()
    {
        var api = Api().Put(DeploymentPath, Deployment(labels: Owned));

        var (outcome, _, reporter) = await PlanAsync(api, Render(Deployment("nginx:2")));

        var result = Assert.Single(outcome.Results);
        Assert.Equal(ObjectAction.Update, result.Action);
        Assert.Equal(["spec.template.spec.containers[0].image"], result.ChangedPaths);
        Assert.Contains("update Deployment apps/web: spec.template.spec.containers[0].image", reporter.Lines);
    }

    [Fact]
    public async Task Plan_ExistingNotOwned_IsConflict()
    {
        var (outcome, api, _) = await PlanAsync(Api().Put(DeploymentPath, Deployment()), Render(Deployment()));

        Assert.True(outcome.Succeeded);
        Assert.Equal(ObjectAction.Conflict, Assert.Single(outcome.Results).Action);
        Assert.Null(outcome.Results[0].ConflictOwner);
        Assert.DoesNotContain(api.Requests, r => r.Method == "PATCH");
    }

    [Fact]
    public async Task Plan_ExistingOfAnotherApp_IsConflict_NamingItsOwner()
    {
        var other = Guid.CreateVersion7().ToString();
        var (outcome, _, _) = await PlanAsync(Api().Put(DeploymentPath, Deployment(labels: $"labels: {{ timeops.io/app: \"{other}\" }}")),
            Render(Deployment()));

        var result = Assert.Single(outcome.Results);
        Assert.Equal((ObjectAction.Conflict, other), (result.Action, result.ConflictOwner));
    }

    [Fact]
    public async Task Plan_Secret_ListsKeyNamesOnly()
    {
        var api = Api().Put(SecretPath, Secret("b2xk", Owned));

        var (outcome, _, reporter) = await PlanAsync(api, Render(Secret("bmV3")), Options(overwrite: true));

        var result = Assert.Single(outcome.Results);
        Assert.Equal(["data.password"], result.ChangedPaths);
        var visible = string.Join("\n", reporter.Lines) + result.Message + outcome.Error;
        Assert.DoesNotContain("bmV3", visible, StringComparison.Ordinal);
        Assert.DoesNotContain("b2xk", visible, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_Secret_ExistingKeysKept()
    {
        var api = Api().Put(SecretPath, Secret("b2xk", Owned));

        var (outcome, _, _) = await PlanAsync(api, Render(Secret("bmV3")));

        var result = Assert.Single(outcome.Results);
        Assert.Equal(ObjectAction.Unchanged, result.Action);
        Assert.Equal("kept from the cluster: password", result.Message);
    }

    [Fact]
    public async Task Plan_PreviousInventoryMinusRender_IsPrune_ExceptNamespaceAndCrd()
    {
        IReadOnlyList<InventoryItem> previous =
        [
            new("apps/v1", "Deployment", "apps", "web"),
            new("v1", "ConfigMap", "apps", "old"),
            new("v1", "Namespace", null, "apps"),
            new("apiextensions.k8s.io/v1", "CustomResourceDefinition", null, "widgets.example.com"),
        ];

        var (outcome, _, _) = await PlanAsync(Api(), Render(Deployment()), previous: previous);

        Assert.Equal(ObjectAction.Prune, outcome.Results.Single(r => r.Key == "/ConfigMap/apps/old").Action);
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single(r => r.Key == "/Namespace//apps").Action);
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single(r => r.Key == "apiextensions.k8s.io/CustomResourceDefinition//widgets.example.com").Action);
    }

    [Fact]
    public async Task Plan_MissingNamespace_IsCreated_WithoutDryRunInIt()
    {
        var (outcome, api, _) = await PlanAsync(new StubKubernetesApi().WithDiscovery(), Render(Deployment()));

        Assert.True(outcome.Succeeded);
        Assert.Equal(ObjectAction.Create, outcome.Results.Single(r => r.Key == "/Namespace//apps").Action);
        Assert.Equal(ObjectAction.Create, outcome.Results.Single(r => r.Key == "apps/Deployment/apps/web").Action);
        Assert.DoesNotContain(api.Requests, r => r.Method == "PATCH" && r.PathAndQuery.StartsWith(DeploymentPath, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Plan_UnknownKind_Fails_UnlessItsCrdIsInTheRender()
    {
        const string widget = "apiVersion: shop.io/v1\nkind: Widget\nmetadata: { name: w }";
        const string crd = """
            apiVersion: apiextensions.k8s.io/v1
            kind: CustomResourceDefinition
            metadata: { name: widgets.shop.io }
            spec: { group: shop.io, names: { kind: Widget, plural: widgets }, scope: Namespaced }
            """;

        var (failed, _, _) = await PlanAsync(Api(), Render(widget));
        var (ok, _, _) = await PlanAsync(Api(), Render(widget, crd));

        Assert.False(failed.Succeeded);
        Assert.Contains("shop.io/v1 Widget", failed.Error, StringComparison.Ordinal);
        Assert.True(ok.Succeeded);
        Assert.Equal(ObjectAction.Create, ok.Results.Single(r => r.Key == "shop.io/Widget/apps/w").Action);
    }

    [Fact]
    public async Task Plan_NeverSendsNonDryRunRequests()
    {
        var api = Api().Put(DeploymentPath, Deployment(labels: Owned)).Put(SecretPath, Secret("b2xk"));

        await PlanAsync(api, Render(Deployment("nginx:2"), Secret("bmV3")), Options(adopt: true),
            previous: [new("v1", "ConfigMap", "apps", "old")]);

        Assert.Empty(api.Writes);
    }

    [Fact]
    public async Task Apply_Conflict_FailsWithoutAdopt()
    {
        var api = Api().Put(DeploymentPath, Deployment());
        await using var session = api.Session();

        var outcome = await Applier.ApplyAsync(session, Render(Deployment("nginx:2")), [], Options(), new RecordingReporter(), Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("Deployment apps/web", outcome.Error, StringComparison.Ordinal);
        Assert.Empty(api.Writes);
    }

    [Fact]
    public async Task Apply_Conflict_AdoptExisting_Applies()
    {
        var api = Api().Put(DeploymentPath, Deployment());
        api.StatusAfterApply[DeploymentPath] = new System.Text.Json.Nodes.JsonObject { ["updatedReplicas"] = 1, ["availableReplicas"] = 1 };
        await using var session = api.Session();

        var outcome = await Applier.ApplyAsync(session, Render(Deployment("nginx:2")), [], Options(adopt: true), new RecordingReporter(), Ct);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal(AppId.ToString(), (string?)api.Objects[DeploymentPath]["metadata"]!["labels"]!["timeops.io/app"]);
        Assert.Equal([new InventoryItem("apps/v1", "Deployment", "apps", "web")], outcome.Inventory);
    }

    [Fact]
    public async Task Apply_ExistingSecret_KeepsClusterValues()
    {
        var api = Api().Put(SecretPath, Secret("b2xk", Owned));
        await using var session = api.Session();
        var render = Render(Secret("bmV3") + "\n  token: dA==");

        var outcome = await Applier.ApplyAsync(session, render, [], Options(), new RecordingReporter(), Ct);

        Assert.True(outcome.Succeeded, outcome.Error);
        var data = api.Objects[SecretPath]["data"]!;
        Assert.Equal("b2xk", (string?)data["password"]);
        Assert.Equal("dA==", (string?)data["token"]);
        Assert.Equal("kept from the cluster: password", outcome.Results.Single().Message);
    }

    [Fact]
    public async Task Apply_OverwriteSecrets_UsesRendered()
    {
        var api = Api().Put(SecretPath, Secret("b2xk", Owned));
        await using var session = api.Session();

        var outcome = await Applier.ApplyAsync(session, Render(Secret("bmV3")), [], Options(overwrite: true), new RecordingReporter(), Ct);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal("bmV3", (string?)api.Objects[SecretPath]["data"]!["password"]);
    }
}
