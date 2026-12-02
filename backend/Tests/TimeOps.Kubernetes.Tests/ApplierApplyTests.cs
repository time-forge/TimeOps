using System.Net;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Manifests;
using Xunit;
using static TimeOps.Kubernetes.Tests.ApplierPlanTests;

namespace TimeOps.Kubernetes.Tests;

public sealed class ApplierApplyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly ServerSideApplier Applier = new(new SteppingTime(), TimeSpan.FromMilliseconds(1));

    private const string JobPath = "/apis/batch/v1/namespaces/apps/jobs/migrate";
    private const string CrdPath = "/apis/apiextensions.k8s.io/v1/customresourcedefinitions/widgets.example.com";

    private static string ConfigMap(string name, string? hook = null, string? labels = null) =>
        $"apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: {name}\n" +
        (hook is null ? "" : $"  annotations: {{ helm.sh/hook: {hook} }}\n") + (labels is null ? "" : $"  {labels}\n");

    private static string CmPath(string name) => $"/api/v1/namespaces/apps/configmaps/{name}";

    private const string HookJob = """
        apiVersion: batch/v1
        kind: Job
        metadata:
          name: migrate
          annotations: { helm.sh/hook: "pre-install,pre-upgrade" }
        spec: { template: { spec: { restartPolicy: Never, containers: [ { name: m, image: busybox } ] } } }
        """;

    private static StubKubernetesApi Api()
    {
        var api = new StubKubernetesApi().WithDiscovery().WithNamespace("apps");
        api.StatusAfterApply[JobPath] = new JsonObject { ["succeeded"] = 1 };
        return api;
    }

    private static async Task<(ApplyOutcome, RecordingReporter)> ApplyAsync(StubKubernetesApi api, IReadOnlyList<Manifest> render,
        IReadOnlyList<InventoryItem>? previous = null, ApplyOptions? options = null)
    {
        await using var session = api.Session();
        var reporter = new RecordingReporter();
        return (await Applier.ApplyAsync(session, render, previous ?? [], options ?? Options(), reporter, Ct), reporter);
    }

    private static List<string> WritePaths(StubKubernetesApi api) =>
        [.. api.Writes.Select(w => $"{w.Method} {w.PathAndQuery.Split('?')[0]}")];

    [Fact]
    public async Task Apply_Order_PreHooksThenMainThenPostHooks()
    {
        var api = Api();

        var (outcome, reporter) = await ApplyAsync(api, Render(ConfigMap("notify", "post-install"), ConfigMap("main"), HookJob));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {JobPath}", $"PATCH {CmPath("main")}", $"PATCH {CmPath("notify")}"], WritePaths(api));
        Assert.Equal([ApplySteps.Apply, ApplySteps.WaitForHealth, ApplySteps.Prune], reporter.Steps);
    }

    [Fact]
    public async Task Apply_TestHooks_Skipped()
    {
        var api = Api();

        await ApplyAsync(api, Render(ConfigMap("main"), ConfigMap("check", "test")));

        Assert.Equal([$"PATCH {CmPath("main")}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_ExistingHookJob_DeletedFirst()
    {
        var api = Api().Put(JobPath, HookJob.Replace("metadata:\n  name: migrate", $"metadata:\n  name: migrate\n  {Owned.Replace("annotations: { timeops.io/revision: \"1\" }", "")}", StringComparison.Ordinal));

        var (outcome, _) = await ApplyAsync(api, Render(HookJob));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"DELETE {JobPath}", $"PATCH {JobPath}"], WritePaths(api));
    }

    private static string HookConfigMap(string name, string hook, string? deletePolicy = null) =>
        $"apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: {name}\n  annotations:\n    helm.sh/hook: \"{hook}\"\n" +
        (deletePolicy is null ? "" : $"    helm.sh/hook-delete-policy: \"{deletePolicy}\"\n");

    [Fact]
    public async Task Apply_FirstApply_RunsInstallHooksOnly()
    {
        var api = Api();

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main"), HookConfigMap("check", "pre-upgrade"),
            HookConfigMap("seed", "post-install"), HookConfigMap("both", "post-install,post-upgrade")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CmPath("main")}", $"PATCH {CmPath("seed")}", $"PATCH {CmPath("both")}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_Upgrade_RunsUpgradeHooksOnly()
    {
        var api = Api();

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main"), HookConfigMap("check", "pre-upgrade"),
            HookConfigMap("seed", "post-install"), HookConfigMap("both", "post-install,post-upgrade")),
            options: Options() with { Upgrade = true });

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CmPath("check")}", $"PATCH {CmPath("main")}", $"PATCH {CmPath("both")}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_HookNamingPreAndPost_RunsInBothPhases()
    {
        var api = Api();

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main"), HookConfigMap("both", "pre-install,post-install")));

        Assert.True(outcome.Succeeded, outcome.Error);
        // before-hook-creation: the pre-phase object is deleted before the post phase creates it again.
        Assert.Equal([$"PATCH {CmPath("both")}", $"PATCH {CmPath("main")}", $"DELETE {CmPath("both")}", $"PATCH {CmPath("both")}"], WritePaths(api));
    }

    [Fact]
    public async Task Plan_ReportsEveryHookOfAPhase()
    {
        var api = Api();
        await using var session = api.Session();

        var plan = await Applier.PlanAsync(session, Render(HookConfigMap("a", "pre-install"), HookConfigMap("b", "pre-install"), ConfigMap("main")),
            [], Options(), new RecordingReporter(), Ct);

        Assert.True(plan.Succeeded, plan.Error);
        Assert.Contains(plan.Results, r => r.Key == "/ConfigMap/apps/a");
        Assert.Contains(plan.Results, r => r.Key == "/ConfigMap/apps/b");
        Assert.Contains(plan.Results, r => r.Key == "/ConfigMap/apps/main");
    }

    [Theory]
    [InlineData("pre-delete")]
    [InlineData("post-delete")]
    [InlineData("pre-rollback")]
    [InlineData("crd-install")]
    public async Task Apply_HooksOfOtherEvents_NeverApplied(string hook)
    {
        // A delete hook (e.g. a job that deletes every database on uninstall) must never run on apply.
        var api = Api();

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main"), HookConfigMap("cleanup", hook)), options: Options() with { Upgrade = true });

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CmPath("main")}"], WritePaths(api));
        Assert.Equal([new InventoryItem("v1", "ConfigMap", "apps", "main")], outcome.Inventory);
    }

    [Fact]
    public async Task Apply_HookSucceeded_DeletedAfterSuccess()
    {
        var api = Api();
        var job = HookJob.Replace("annotations: { helm.sh/hook: \"pre-install,pre-upgrade\" }",
            "annotations: { helm.sh/hook: \"pre-install\", helm.sh/hook-delete-policy: \"before-hook-creation,hook-succeeded\" }", StringComparison.Ordinal);

        var (outcome, reporter) = await ApplyAsync(api, Render(job, ConfigMap("main")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {JobPath}", $"DELETE {JobPath}", $"PATCH {CmPath("main")}"], WritePaths(api));
        Assert.Contains(reporter.Lines, l => l.Contains("hook-succeeded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apply_HookSucceeded_DeletedOnlyAfterEveryHookOfThePhase_InReverse()
    {
        // As Helm: a hook Job's ServiceAccount (also a hook-succeeded hook) must outlive the Job, so nothing is deleted
        // before every hook of the phase has succeeded, then in reverse order.
        var api = Api();
        var job = HookJob.Replace("annotations: { helm.sh/hook: \"pre-install,pre-upgrade\" }",
            "annotations: { helm.sh/hook: \"pre-install\", helm.sh/hook-delete-policy: \"before-hook-creation,hook-succeeded\" }", StringComparison.Ordinal);

        var (outcome, _) = await ApplyAsync(api, Render(HookConfigMap("sa", "pre-install", "before-hook-creation,hook-succeeded"), job,
            ConfigMap("main")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CmPath("sa")}", $"PATCH {JobPath}", $"DELETE {JobPath}", $"DELETE {CmPath("sa")}", $"PATCH {CmPath("main")}"],
            WritePaths(api));
    }

    [Fact]
    public async Task Apply_KeptHook_NotDeletedBeforeCreation_AppliedOver()
    {
        // OpenEverest's default PodSchedulingPolicies: post-install hooks with resource-policy keep and a finalizer
        // that blocks deletion. Deleting them first would wait forever.
        var kept = HookConfigMap("psp", "pre-install") + "    helm.sh/resource-policy: keep\n";
        var api = Api().Put(CmPath("psp"),
            $"apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: psp\n  " +
            Owned.Replace("annotations: { ", "annotations: { helm.sh/resource-policy: keep, ", StringComparison.Ordinal));

        var (outcome, _) = await ApplyAsync(api, Render(kept, ConfigMap("main")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CmPath("psp")}", $"PATCH {CmPath("main")}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_KeptHook_NotDeletedByHookSucceeded()
    {
        var api = Api();
        var kept = HookConfigMap("psp", "pre-install", "hook-succeeded") + "    helm.sh/resource-policy: keep\n";

        var (outcome, _) = await ApplyAsync(api, Render(kept, ConfigMap("main")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CmPath("psp")}", $"PATCH {CmPath("main")}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_Hooks_RunByWeightThenKindOrder()
    {
        var api = Api();
        var heavy = HookConfigMap("heavy", "post-install") + "    helm.sh/hook-weight: \"5\"\n";
        var light = HookConfigMap("light", "post-install") + "    helm.sh/hook-weight: \"-5\"\n";

        var (outcome, _) = await ApplyAsync(api, Render(heavy, HookConfigMap("plain", "post-install"), light, ConfigMap("main")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CmPath("main")}", $"PATCH {CmPath("light")}", $"PATCH {CmPath("plain")}", $"PATCH {CmPath("heavy")}"],
            WritePaths(api));
    }

    [Fact]
    public async Task Apply_HookFails_OnlyThatHookDeletedByHookFailed_EarlierHooksKept()
    {
        var api = Api();
        api.StatusAfterApply[JobPath] = new JsonObject { ["conditions"] = new JsonArray(new JsonObject { ["type"] = "Failed", ["status"] = "True" }) };
        var job = HookJob.Replace("annotations: { helm.sh/hook: \"pre-install,pre-upgrade\" }",
            "annotations: { helm.sh/hook: \"pre-install\", helm.sh/hook-delete-policy: \"hook-succeeded,hook-failed\" }", StringComparison.Ordinal);

        var (outcome, _) = await ApplyAsync(api, Render(HookConfigMap("sa", "pre-install", "hook-succeeded"), job, ConfigMap("main")));

        Assert.False(outcome.Succeeded);
        Assert.Equal([$"PATCH {CmPath("sa")}", $"PATCH {JobPath}", $"DELETE {JobPath}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_HookFailed_DeletedAfterFailure_AndApplyStops()
    {
        var api = Api();
        api.StatusAfterApply[JobPath] = new JsonObject { ["conditions"] = new JsonArray(new JsonObject { ["type"] = "Failed", ["status"] = "True" }) };
        var job = HookJob.Replace("annotations: { helm.sh/hook: \"pre-install,pre-upgrade\" }",
            "annotations: { helm.sh/hook: \"pre-install\", helm.sh/hook-delete-policy: \"hook-failed\" }", StringComparison.Ordinal);

        var (outcome, _) = await ApplyAsync(api, Render(job, ConfigMap("main")));

        Assert.False(outcome.Succeeded);
        Assert.Equal([$"PATCH {JobPath}", $"DELETE {JobPath}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_HookWithoutPolicy_EarlierObjectDeletedBeforeCreation()
    {
        // Helm's default policy is before-hook-creation, for every kind (not only Jobs).
        var api = Api().Put(CmPath("seed"), $"apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: seed\n  {Owned}");

        var (outcome, _) = await ApplyAsync(api, Render(HookConfigMap("seed", "pre-install"), ConfigMap("main")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"DELETE {CmPath("seed")}", $"PATCH {CmPath("seed")}", $"PATCH {CmPath("main")}"], WritePaths(api));
    }

    [Fact]
    public async Task Apply_Prune_KeepsResourcePolicyKeep()
    {
        var api = Api().Put(CmPath("accounts"),
            $"apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: accounts\n  labels: {{ timeops.io/app: \"{AppId}\" }}\n  annotations: {{ helm.sh/resource-policy: keep }}");

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main")), previous: [new("v1", "ConfigMap", "apps", "accounts")]);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.DoesNotContain($"DELETE {CmPath("accounts")}", WritePaths(api));
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single(r => r.Key == "/ConfigMap/apps/accounts").Action);
    }

    [Fact]
    public async Task Uninstall_KeepsResourcePolicyKeep()
    {
        var api = Api().Put(CmPath("accounts"),
            $"apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: accounts\n  labels: {{ timeops.io/app: \"{AppId}\" }}\n  annotations: {{ helm.sh/resource-policy: keep }}");
        await using var session = api.Session();

        var outcome = await Applier.UninstallAsync(session, [new("v1", "ConfigMap", "apps", "accounts")], Options(), new RecordingReporter(), Ct);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Empty(WritePaths(api));
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single().Action);
    }

    [Fact]
    public async Task Apply_HooksNotInInventory()
    {
        var (outcome, _) = await ApplyAsync(Api(), Render(ConfigMap("main"), HookJob, ConfigMap("notify", "post-upgrade")));

        Assert.Equal([new InventoryItem("v1", "ConfigMap", "apps", "main")], outcome.Inventory);
    }

    [Fact]
    public async Task Apply_CrdThenWaitEstablishedThenCustomResource()
    {
        const string crd = """
            apiVersion: apiextensions.k8s.io/v1
            kind: CustomResourceDefinition
            metadata: { name: widgets.example.com }
            spec: { group: example.com, names: { kind: Gizmo, plural: gizmos }, scope: Namespaced }
            """;
        var api = Api();
        var crdReads = 0;
        var establishedAt = -1;
        api.On("GET", CrdPath, _ => ++crdReads switch
        {
            1 => (HttpStatusCode.NotFound, "{}"),
            2 => (HttpStatusCode.OK, """{"apiVersion":"apiextensions.k8s.io/v1","kind":"CustomResourceDefinition","metadata":{"name":"widgets.example.com"}}"""),
            _ => Established(),
        });
        (HttpStatusCode, string) Established()
        {
            if (establishedAt < 0) establishedAt = api.Requests.Count - 1;
            return (HttpStatusCode.OK, """{"apiVersion":"apiextensions.k8s.io/v1","kind":"CustomResourceDefinition","status":{"conditions":[{"type":"Established","status":"True"}]}}""");
        }

        var (outcome, _) = await ApplyAsync(api, Render("apiVersion: example.com/v1\nkind: Gizmo\nmetadata: { name: g }", crd));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"PATCH {CrdPath}", "PATCH /apis/example.com/v1/namespaces/apps/gizmos/g"], WritePaths(api));
        Assert.True(establishedAt >= 0);
        Assert.True(establishedAt < api.Requests.FindIndex(r => r.Method == "PATCH" && r.PathAndQuery.Contains("gizmos", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Apply_CreatesMissingNamespace_NeverInInventoryForPrune()
    {
        var api = new StubKubernetesApi().WithDiscovery();

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main")));

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal(["PATCH /api/v1/namespaces/apps", $"PATCH {CmPath("main")}"], WritePaths(api));
        Assert.Equal([new InventoryItem("v1", "ConfigMap", "apps", "main")], outcome.Inventory);
    }

    [Fact]
    public async Task Apply_Prunes_ReverseOrder_AfterHealthy()
    {
        var owned = $"labels: {{ timeops.io/app: \"{AppId}\" }}";
        var api = Api()
            .Put(CmPath("old-config"), ConfigMap("old-config", labels: owned))
            .Put("/api/v1/namespaces/apps/services/old-svc", $"apiVersion: v1\nkind: Service\nmetadata:\n  name: old-svc\n  {owned}")
            .Put("/apis/apps/v1/namespaces/apps/deployments/old-web", $"apiVersion: apps/v1\nkind: Deployment\nmetadata:\n  name: old-web\n  {owned}");
        IReadOnlyList<InventoryItem> previous =
        [
            new("v1", "ConfigMap", "apps", "old-config"),
            new("v1", "Service", "apps", "old-svc"),
            new("apps/v1", "Deployment", "apps", "old-web"),
            new("v1", "Namespace", null, "apps"),
        ];

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main")), previous);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal(
        [
            $"PATCH {CmPath("main")}",
            "DELETE /apis/apps/v1/namespaces/apps/deployments/old-web",
            "DELETE /api/v1/namespaces/apps/services/old-svc",
            $"DELETE {CmPath("old-config")}",
        ], WritePaths(api));
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single(r => r.Key == "/Namespace//apps").Action);
        Assert.Equal([new InventoryItem("v1", "ConfigMap", "apps", "main")], outcome.Inventory);
    }

    [Fact]
    public async Task Prune_ObjectNowManagedElsewhere_IsKept()
    {
        var api = Api().Put(CmPath("old"), ConfigMap("old", labels: "labels: { timeops.io/app: other }"));

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("main")), [new("v1", "ConfigMap", "apps", "old")]);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.DoesNotContain(api.Writes, w => w.Method == "DELETE");
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single(r => r.Key == "/ConfigMap/apps/old").Action);
    }

    [Fact]
    public async Task Apply_HealthTimeout_FailsWithDetail()
    {
        var api = Api();
        api.StatusAfterApply[DeploymentPath] = new JsonObject { ["updatedReplicas"] = 1, ["availableReplicas"] = 1 };

        var (outcome, reporter) = await ApplyAsync(api, Render(Deployment().Replace("replicas: 1", "replicas: 3", StringComparison.Ordinal)));

        Assert.False(outcome.Succeeded);
        Assert.Equal("Deployment apps/web: 1/3 ready after 30s", outcome.Error);
        Assert.Single(reporter.Lines, l => l == "Deployment apps/web: 1/3 ready");
        Assert.DoesNotContain(ApplySteps.Prune, reporter.Steps);
    }

    [Fact]
    public async Task Apply_ImmutableFieldError_FailsWithApiMessage()
    {
        var api = Api().On("PATCH", DeploymentPath, HttpStatusCode.UnprocessableEntity,
            """{"kind":"Status","status":"Failure","reason":"Invalid","code":422,"message":"Deployment.apps \"web\" is invalid: spec.selector: field is immutable"}""");

        var (outcome, _) = await ApplyAsync(api, Render(Deployment()));

        Assert.False(outcome.Succeeded);
        Assert.Contains("field is immutable", outcome.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_FailsMidway_InventoryIsPreviousUnionApplied()
    {
        var api = Api().On("PATCH", DeploymentPath, HttpStatusCode.UnprocessableEntity, """{"kind":"Status","reason":"Invalid","message":"bad"}""");

        var (outcome, _) = await ApplyAsync(api, Render(ConfigMap("a"), Deployment()), [new("v1", "ConfigMap", "apps", "old")]);

        Assert.False(outcome.Succeeded);
        Assert.Equal([new("v1", "ConfigMap", "apps", "old"), new InventoryItem("v1", "ConfigMap", "apps", "a")], outcome.Inventory);
    }

    [Fact]
    public async Task Uninstall_DeletesReverseOrder_KeepsNamespaceAndCrd()
    {
        var owned = $"labels: {{ timeops.io/app: \"{AppId}\" }}";
        var api = Api()
            .Put(CmPath("a"), ConfigMap("a", labels: owned))
            .Put(DeploymentPath, Deployment(labels: owned))
            .Put(CrdPath, "apiVersion: apiextensions.k8s.io/v1\nkind: CustomResourceDefinition\nmetadata: { name: widgets.example.com }");
        IReadOnlyList<InventoryItem> inventory =
        [
            new("v1", "Namespace", null, "apps"),
            new("apiextensions.k8s.io/v1", "CustomResourceDefinition", null, "widgets.example.com"),
            new("v1", "ConfigMap", "apps", "a"),
            new("apps/v1", "Deployment", "apps", "web"),
        ];
        await using var session = api.Session();
        var reporter = new RecordingReporter();

        var outcome = await Applier.UninstallAsync(session, inventory, Options(), reporter, Ct);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal([$"DELETE {DeploymentPath}", $"DELETE {CmPath("a")}"], WritePaths(api));
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single(r => r.Key == "/Namespace//apps").Action);
        Assert.Equal(ObjectAction.Kept, outcome.Results.Single(r => r.Key.EndsWith("widgets.example.com", StringComparison.Ordinal)).Action);
        Assert.Equal(ObjectAction.Delete, outcome.Results.Single(r => r.Key == "apps/Deployment/apps/web").Action);
        Assert.Empty(outcome.Inventory);
        Assert.Equal([ApplySteps.Delete, ApplySteps.WaitForDeletion], reporter.Steps);
    }

    [Fact]
    public async Task Uninstall_AlreadyGone_IsOk()
    {
        await using var session = Api().Session();

        var outcome = await Applier.UninstallAsync(session, [new("v1", "ConfigMap", "apps", "gone")], Options(), new RecordingReporter(), Ct);

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Empty(outcome.Inventory);
    }

    [Fact]
    public async Task Apply_CancelledMidway_AbortsWithPreviousUnionApplied()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var api = Api().On("PATCH", DeploymentPath, request =>
        {
            if (!request.PathAndQuery.Contains("dryRun=All", StringComparison.Ordinal)) cts.Cancel();
            return (HttpStatusCode.OK, request.Body!);
        });
        await using var session = api.Session();

        var aborted = await Assert.ThrowsAsync<ApplyAbortedException>(() => Applier.ApplyAsync(session,
            Render(ConfigMap("a"), Deployment()), [new("v1", "ConfigMap", "apps", "old")], Options(), new RecordingReporter(), cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(aborted.InnerException);
        Assert.Contains(new InventoryItem("v1", "ConfigMap", "apps", "old"), aborted.Partial.Inventory);
        Assert.Contains(new InventoryItem("v1", "ConfigMap", "apps", "a"), aborted.Partial.Inventory);
        Assert.False(aborted.Partial.Succeeded);
    }

    [Fact]
    public async Task Apply_ConnectionLostMidway_AbortsWithPreviousUnionApplied()
    {
        var api = Api().On("PATCH", DeploymentPath, _ => throw new HttpRequestException("connection reset"));
        await using var session = api.Session();

        var aborted = await Assert.ThrowsAsync<ApplyAbortedException>(() => Applier.ApplyAsync(session,
            Render(ConfigMap("a"), Deployment()), [], Options(), new RecordingReporter(), Ct));

        Assert.IsType<HttpRequestException>(aborted.InnerException);
        Assert.Equal([new InventoryItem("v1", "ConfigMap", "apps", "a")], aborted.Partial.Inventory);
    }

    [Fact]
    public async Task Apply_ChangedStoreValue_LandsOnLiveSecret()
    {
        var api = Api();
        var old = Convert.ToBase64String("oldpass"u8.ToArray());
        api.Put(ApplierPlanTests.SecretPath, $$"""
            apiVersion: v1
            kind: Secret
            metadata: { name: db, namespace: apps, labels: { {{Ownership.AppLabel}}: "{{ApplierPlanTests.AppId}}" } }
            data: { password: "{{old}}" }
            """);
        var render = Render("apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { password: newpass }");

        var (outcome, _) = await ApplyAsync(api, render, options: ApplierPlanTests.Options() with { StoreValues = ["newpass"] });

        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal(Convert.ToBase64String("newpass"u8.ToArray()), (string?)api.Objects[ApplierPlanTests.SecretPath]["data"]!["password"]);
    }
}
