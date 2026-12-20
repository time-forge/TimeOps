using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Kubernetes.Secrets;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>Runs resolve workspace secrets at execution, deliver them into Secrets and never store them.</summary>
public sealed class AppRunSecretTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Value = "hunter2-very-secret";
    private const string NewValue = "rotated-value-42";

    private sealed record Seeded(TestWorkspace Ws, Guid ClusterId, Guid SecretId, string Ns);

    private async Task<Seeded> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var secret = await SecretRequests.CreateAsync(ws, "DB_PASSWORD", Value);
        var cluster = await ClusterRequests.CreateAsync(ws);
        return new Seeded(ws, cluster.Id, secret.Id, "ns-" + Guid.NewGuid().ToString("N")[..12]);
    }

    private static Task<AppResponse> ChartAsync(Seeded s, string values, IReadOnlyList<string>? managedKeys = null) =>
        AppTests.CreateAsync(s.Ws, new CreateAppRequest(s.ClusterId, "web", s.Ns, AppSourceType.HelmRepo, "https://charts.example.com", "web",
            "1.0.0", values, null, false, false, null, null, managedKeys));

    private static Task<AppResponse> YamlAsync(Seeded s, string yaml) =>
        AppTests.CreateAsync(s.Ws, new CreateAppRequest(s.ClusterId, "web", s.Ns, AppSourceType.Yaml, null, null, null, null, yaml, false, false, null));

    private const string SecretYaml = "apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { P: \"${{ secrets.DB_PASSWORD }}\" }";

    private const string DeploymentReadingDb = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web }
        spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx, envFrom: [ { secretRef: { name: db } } ] } ] } } }
        """;

    private string SecretPath(Seeded s, string name) => $"/api/v1/namespaces/{s.Ns}/secrets/{name}";

    private string? Data(Seeded s, string secret, string key) =>
        api.Kube.Objects.TryGetValue(SecretPath(s, secret), out var obj) && (string?)obj["data"]?[key] is { } b64
            ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64))
            : null;

    private static async Task<string> LogsAsync(TestWorkspace ws, Guid runId) =>
        string.Join("\n", (await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync(
            ws.Url($"{AppRunEndpoints.Group}/{runId}/logs?afterSeq=0"), Ct))).Select(l => l.Text));

    private static Task<HttpResponseMessage> SetValueAsync(Seeded s, string value) => SecretRequests.PutAsync(s.Ws, s.SecretId, value);

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_HelmValues_RendererGetsValue_RunStoresNone()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "auth:\n  password: ${{ secrets.DB_PASSWORD }}");

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains(api.Renderer.Requests, r => r.Namespace == s.Ns && r.ValuesYaml!.Contains(Value, StringComparison.Ordinal)
                                                    && r.SensitiveValues!.Contains(Value)); // helm masks its error output with them
        Assert.Contains("${{ secrets.DB_PASSWORD }}", done.Snapshot.ValuesYaml, StringComparison.Ordinal);
        var detail = await s.Ws.Client.GetStringAsync(s.Ws.Url($"{AppRunEndpoints.Group}/{done.Run.Id}"), Ct);
        Assert.DoesNotContain(Value, detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, await LogsAsync(s.Ws, done.Run.Id), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_YamlStringData_SecretAppliedWithValue()
    {
        var s = await SeedAsync();
        var app = await YamlAsync(s, SecretYaml);

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(Value, Data(s, "db", "P"));
    }

    [Fact]
    public async Task Run_ManagedSecret_CreatedAndInventoried()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "existingSecret: web-secrets", ["DB_PASSWORD"]);

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(Value, Data(s, "web-secrets", "DB_PASSWORD"));
        Assert.Contains(done.Objects, o => o.Key == $"/Secret/{s.Ns}/web-secrets");
    }

    [Fact]
    public async Task Run_ChangedValue_ReplacesLiveSecret_AndChecksum_AndSecretsChanged()
    {
        var s = await SeedAsync();
        api.Kube.StatusAfterApply[$"/apis/apps/v1/namespaces/{s.Ns}/deployments/web"] = new JsonObject
        {
            ["observedGeneration"] = 1000, ["replicas"] = 1, ["updatedReplicas"] = 1, ["availableReplicas"] = 1, ["readyReplicas"] = 1,
        };
        var app = await YamlAsync(s, SecretYaml + "\n---\n" + DeploymentReadingDb);
        var first = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);
        Assert.Equal(RunStatus.Succeeded, first.Run.Status);
        var checksum = Checksum(s);
        Assert.False((await AppAsync(s.Ws, app.Id)).SecretsChanged);

        await ApiAssert.Success<TimeOps.Contracts.Secrets.WorkspaceSecretResponse>(await SetValueAsync(s, NewValue));
        Assert.True((await AppAsync(s.Ws, app.Id)).SecretsChanged);
        var second = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, second.Run.Status);
        Assert.Equal(NewValue, Data(s, "db", "P"));
        Assert.NotNull(checksum);
        Assert.NotEqual(checksum, Checksum(s));
        Assert.False((await AppAsync(s.Ws, app.Id)).SecretsChanged);
    }

    private string? Checksum(Seeded s) =>
        (string?)api.Kube.Objects[$"/apis/apps/v1/namespaces/{s.Ns}/deployments/web"]["spec"]!["template"]!["metadata"]?["annotations"]?[RolloutStamp.ChecksumAnnotation];

    private static async Task<AppResponse> AppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<AppResponse>(await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{appId}"), Ct));

    [Fact]
    public async Task Run_ChartRenderedSecret_ChangedValueLands()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, $"{FakeManifestRenderer.RenderSecretKey}: ${{{{ secrets.DB_PASSWORD }}}}");
        await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);
        await SetValueAsync(s, NewValue);

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(NewValue, Data(s, FakeManifestRenderer.ChartSecretName, "password"));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_LeakOutsideSecret_IsWarningNotFailure()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, $"{FakeManifestRenderer.RenderConfigMapKey}: ${{{{ secrets.DB_PASSWORD }}}}");

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        var warning = Assert.Single(done.Warnings);
        Assert.Contains("DB_PASSWORD", warning, StringComparison.Ordinal);
        Assert.Contains($"ConfigMap/{FakeManifestRenderer.ChartConfigMapName}", warning, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, warning, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_RenderErrorEchoingValue_IsMasked()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "p: ${{ secrets.DB_PASSWORD }}");
        api.Renderer.FailNext($"template: values.yaml: password {Value} is too weak");

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.DoesNotContain(Value, done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains(ValueMask.Masked, done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, string.Join(" ", done.Steps.Select(st => st.Message)), StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_ApiErrorEchoingValue_NeverStored()
    {
        var s = await SeedAsync();
        api.Kube.On("PATCH", SecretPath(s, "db"), HttpStatusCode.UnprocessableEntity,
            $$"""{"kind":"Status","reason":"Invalid","message":"Secret \"db\" is invalid: stringData.P: {{Value}} is not allowed"}""");
        var app = await YamlAsync(s, SecretYaml);

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        var detail = await s.Ws.Client.GetStringAsync(s.Ws.Url($"{AppRunEndpoints.Group}/{done.Run.Id}"), Ct);
        Assert.DoesNotContain(Value, detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, await LogsAsync(s.Ws, done.Run.Id), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_RecordsSecretVersions()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "p: ${{ secrets.DB_PASSWORD }}");
        var first = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);
        await SetValueAsync(s, NewValue);

        var second = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(1, Assert.Single(first.SecretVersions, v => v.Key == "DB_PASSWORD").Value);
        Assert.Equal(2, Assert.Single(second.SecretVersions, v => v.Key == "DB_PASSWORD").Value);
        Assert.Contains("DB_PASSWORD (v2)", await LogsAsync(s.Ws, second.Run.Id), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_ManagedSecretNameTakenByRender_Fails()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, new CreateAppRequest(s.ClusterId, "web", s.Ns, AppSourceType.HelmRepo,
            "https://charts.example.com", "web", "1.0.0", $"{FakeManifestRenderer.RenderSecretKey}: x-value", null, false, false, null,
            FakeManifestRenderer.ChartSecretName, ["DB_PASSWORD"]));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains(FakeManifestRenderer.ChartSecretName, done.Run.ErrorMessage, StringComparison.Ordinal);
    }

    private const string Escaped = "$${{ secrets.DB_PASSWORD }}";
    private const string Literal = "${{ secrets.DB_PASSWORD }}";

    [Fact]
    public async Task Run_EscapedPlaceholder_DeployedLiteral_InSecretAndConfigMap()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s,
            FakeManifestRenderer.RenderSecretKey + ": " + Escaped + "\n" + FakeManifestRenderer.RenderConfigMapKey + ": " + Escaped);

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        // The escape survives helm (kept as $${{) and is undone after rendering: never resolved, even inside a Secret.
        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(Literal, Data(s, FakeManifestRenderer.ChartSecretName, "password"));
        Assert.Equal(Literal,
            (string?)api.Kube.Objects[$"/api/v1/namespaces/{s.Ns}/configmaps/{FakeManifestRenderer.ChartConfigMapName}"]["data"]!["v"]);
        Assert.Empty(done.SecretVersions);
    }

    [Fact]
    public async Task Run_ValueHoldingAReference_IsNotResolvedAgain()
    {
        var s = await SeedAsync();
        const string tricky = "pre-${{ secrets.NOT_A_SECRET }}-post";
        await ApiAssert.Success<TimeOps.Contracts.Secrets.WorkspaceSecretResponse>(await SetValueAsync(s, tricky));
        var app = await ChartAsync(s, FakeManifestRenderer.RenderSecretKey + ": " + Literal);

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(tricky, Data(s, FakeManifestRenderer.ChartSecretName, "password"));
    }

    [Fact]
    public async Task Run_ChartOwnReference_InSecret_ResolvedAndTracked()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, FakeManifestRenderer.ChartSecretRefKey + ": DB_PASSWORD");
        Assert.Empty(app.SecretRefs); // unknown until a run renders the chart
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan)).Run.Status);
        Assert.Empty((await AppAsync(s.Ws, app.Id)).SecretRefs); // a plan records nothing on the application

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(Value, Data(s, FakeManifestRenderer.ChartRefSecretName, "password"));
        Assert.Equal(FakeManifestRenderer.ChartTokenPrefix + Value, Data(s, FakeManifestRenderer.ChartRefSecretName, "token"));
        Assert.Equal(1, Assert.Single(done.SecretVersions, v => v.Key == "DB_PASSWORD").Value);
        var logs = await LogsAsync(s.Ws, done.Run.Id);
        Assert.Contains("referenced by the rendered manifests: DB_PASSWORD (v1)", logs, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, logs, StringComparison.Ordinal);
        var applied = await AppAsync(s.Ws, app.Id);
        Assert.Equal(["DB_PASSWORD"], applied.SecretRefs);
        Assert.False(applied.SecretsChanged);

        // Tracked like a source reference: in use (delete refused), and a new value means "needs apply".
        await ApiAssert.Error(await s.Ws.Client.DeleteAsync(SecretRequests.Url(s.Ws, $"/{s.SecretId}"), Ct), HttpStatusCode.Conflict,
            TimeOps.Application.Features.Secrets.SecretErrors.Codes.InUse);
        await ApiAssert.Success<TimeOps.Contracts.Secrets.WorkspaceSecretResponse>(await SetValueAsync(s, NewValue));
        Assert.True((await AppAsync(s.Ws, app.Id)).SecretsChanged);
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply)).Run.Status);
        Assert.Equal(NewValue, Data(s, FakeManifestRenderer.ChartRefSecretName, "password"));
        Assert.Equal(FakeManifestRenderer.ChartTokenPrefix + NewValue, Data(s, FakeManifestRenderer.ChartRefSecretName, "token")); // b64enc data too
        Assert.False((await AppAsync(s.Ws, app.Id)).SecretsChanged);
    }

    [Fact]
    public async Task Run_ChartOwnReference_GroupScopeChangedAfterSave_FailsBeforePlan()
    {
        var s = await SeedAsync();
        // Only the chart references the name: the save checked nothing, the pass after rendering checks the scopes.
        var app = await ChartAsync(s, FakeManifestRenderer.ChartSecretRefKey + ": DB_PASSWORD");
        using (var scope = api.Services.CreateScope())
        {
            var groups = scope.ServiceProvider.GetRequiredService<IVariableGroupRepository>();
            var group = (await groups.FindAsync(s.Ws.Id, s.Ws.Id, Ct))!; // the default group (id = workspace id)
            group.Update(null, [(s.ClusterId, "*-prd", null)], "tester", DateTime.UtcNow);
            await groups.SaveChangesAsync(Ct);
        }

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("scopes", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.False(api.Kube.Objects.ContainsKey(SecretPath(s, FakeManifestRenderer.ChartRefSecretName)));
        Assert.False(api.Kube.Objects.ContainsKey($"/api/v1/namespaces/{s.Ns}/configmaps/web"));
    }

    [Fact]
    public async Task ChartAndSourceReferenceSameName_SourceRemoved_StillInUse()
    {
        var s = await SeedAsync();
        var chartOnly = FakeManifestRenderer.ChartSecretRefKey + ": DB_PASSWORD";
        var app = await ChartAsync(s, chartOnly + "\n" + FakeManifestRenderer.RenderSecretKey + ": " + Literal);
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply)).Run.Status);

        await ApiAssert.Success<AppResponse>(await s.Ws.Client.PutAsJsonAsync(s.Ws.Url($"{AppEndpoints.Group}/{app.Id}"),
            new UpdateAppRequest(AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", chartOnly, null, false, false, null),
            TestJson.Options, Ct));

        // The deployed chart still reads it: the source no longer names it, the last apply's render does.
        Assert.Equal(["DB_PASSWORD"], (await AppAsync(s.Ws, app.Id)).SecretRefs);
        await ApiAssert.Error(await s.Ws.Client.DeleteAsync(SecretRequests.Url(s.Ws, $"/{s.SecretId}"), Ct), HttpStatusCode.Conflict,
            TimeOps.Application.Features.Secrets.SecretErrors.Codes.InUse);
    }

    [Fact]
    public async Task Run_ChartOwnReference_Unknown_FailsBeforePlan()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, FakeManifestRenderer.ChartSecretRefKey + ": NOPE");

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("rendered manifests reference secret `NOPE`", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.False(api.Kube.Objects.ContainsKey($"/api/v1/namespaces/{s.Ns}/configmaps/web"));
    }

    [Fact]
    public async Task Run_ChartOwnReference_OutsideSecret_Fails()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, FakeManifestRenderer.ChartConfigRefKey + ": DB_PASSWORD");

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("outside a Secret", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("ConfigMap/" + FakeManifestRenderer.ChartRefConfigMapName, done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.False(api.Kube.Objects.ContainsKey($"/api/v1/namespaces/{s.Ns}/configmaps/web"));
    }

    [Fact]
    public async Task Run_DeletedSecret_FailsBeforeConnect()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "p: ${{ secrets.DB_PASSWORD }}");
        using (var scope = api.Services.CreateScope())
        {
            var secrets = scope.ServiceProvider.GetRequiredService<IWorkspaceSecretRepository>();
            secrets.Delete((await secrets.FindAsync(s.Ws.Id, s.SecretId, Ct))!);
            await secrets.SaveChangesAsync(Ct);
        }
        var sessionsBefore = api.Sessions.Count;

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("DB_PASSWORD", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("no longer exists", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(sessionsBefore, api.Sessions.Count);
    }

    [Fact]
    public async Task Run_ManagedSecret_WorkloadWithNamespace_RollsOnChange()
    {
        var s = await SeedAsync();
        var deployment = $"apiVersion: apps/v1\nkind: Deployment\nmetadata: {{ name: web, namespace: {s.Ns} }}\n" +
                         "spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx, envFrom: [ { secretRef: { name: web-secrets } } ] } ] } } }";
        api.Kube.StatusAfterApply[$"/apis/apps/v1/namespaces/{s.Ns}/deployments/web"] = new JsonObject
        {
            ["observedGeneration"] = 1000, ["replicas"] = 1, ["updatedReplicas"] = 1, ["availableReplicas"] = 1, ["readyReplicas"] = 1,
        };
        var app = await AppTests.CreateAsync(s.Ws, new CreateAppRequest(s.ClusterId, "web", s.Ns, AppSourceType.Yaml, null, null, null, null,
            deployment, false, false, null, null, ["DB_PASSWORD"]));
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply)).Run.Status);
        var checksum = Checksum(s);

        await SetValueAsync(s, NewValue);
        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply)).Run.Status);

        Assert.NotNull(checksum);
        Assert.NotEqual(checksum, Checksum(s));
        Assert.Equal(NewValue, Data(s, "web-secrets", "DB_PASSWORD"));
    }

    [Fact]
    public async Task Run_ShortValue_ReplacesLiveSecret()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "existingSecret: web-secrets", ["DB_PASSWORD"]);
        await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);
        await SetValueAsync(s, "abc");

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal("abc", Data(s, "web-secrets", "DB_PASSWORD"));
    }

    [Fact]
    public async Task Run_SourceSavedBeforeSecrets_WithLiteralBraces_StillDeploys()
    {
        var s = await SeedAsync();
        const string values = "ci: echo ${{ github.sha }}";
        Guid appId;
        using (var scope = api.Services.CreateScope())
        {
            // Saved before secrets existed: today's validation would refuse it, so it is seeded directly.
            var protector = scope.ServiceProvider.GetRequiredService<TimeOps.Application.Abstractions.ISecretProtector>();
            var (yamlCt, valuesCt) = TimeOps.Application.Features.Apps.AppSourceProtection.Protect(protector, s.Ws.Id, null, values);
            var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
            var app = new TimeOps.Domains.Entities.App(s.Ws.Id, s.ClusterId, "legacy", s.Ns, TimeOps.Domains.Entities.AppSourceType.HelmRepo,
                "https://charts.example.com", "web", "1.0.0", yamlCt, valuesCt, false, false, TimeOps.Domains.Entities.App.DefaultTimeoutSeconds,
                "tester", DateTime.UtcNow);
            await apps.AddAsync(app, Ct);
            await apps.SaveChangesAsync(Ct);
            appId = app.Id;
        }

        var done = await AppRunTests.RunAsync(s.Ws, appId, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains(api.Renderer.Requests, r => r.Namespace == s.Ns && r.ValuesYaml!.Contains("${{ github.sha }}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_UnexpectedErrorQuotingValue_NotInApiLog()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "p: ${{ secrets.DB_PASSWORD }}");
        api.Renderer.ThrowNext(new InvalidOperationException($"crashed while reading {Value}"));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains(api.Logs.Entries, e => e.Contains("crashed while reading", StringComparison.Ordinal));
        Assert.DoesNotContain(api.Logs.Entries, e => e.Contains(Value, StringComparison.Ordinal));
    }
}
