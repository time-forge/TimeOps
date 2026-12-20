using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Variables;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.FeatureTests.VariableTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Kubernetes.Secrets;
using Xunit;
using AppRunMode = TimeOps.Contracts.Apps.AppRunMode;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>Runs resolve workspace variables at execution, put them anywhere in the manifests and record their values.</summary>
public sealed class AppRunVariableTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Url = "https://a.example.com";
    private const string NewUrl = "https://b.example.com";
    private const string SecretValue = "hunter2-very-secret";

    private sealed record Seeded(TestWorkspace Ws, Guid ClusterId, Guid VariableId, string Ns);

    private async Task<Seeded> SeedAsync(string value = Url)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", value);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var s = new Seeded(ws, cluster.Id, variable.Id, "ns-" + Guid.NewGuid().ToString("N")[..12]);
        api.Kube.StatusAfterApply[DeploymentPath(s)] = new JsonObject
        {
            ["observedGeneration"] = 1000, ["replicas"] = 1, ["updatedReplicas"] = 1, ["availableReplicas"] = 1, ["readyReplicas"] = 1,
        };
        return s;
    }

    private static Task<HttpResponseMessage> PostChartAsync(Seeded s, string values) =>
        AppTests.PostAsync(s.Ws, new CreateAppRequest(s.ClusterId, "web", s.Ns, AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0",
            values, null, false, false, null));

    private static Task<HttpResponseMessage> PostYamlAsync(Seeded s, string yaml) =>
        AppTests.PostAsync(s.Ws, new CreateAppRequest(s.ClusterId, "web", s.Ns, AppSourceType.Yaml, null, null, null, null, yaml, false, false, null));

    private static async Task<AppResponse> ChartAsync(Seeded s, string values) => await ApiAssert.Success<AppResponse>(await PostChartAsync(s, values));

    private static async Task<AppResponse> YamlAsync(Seeded s, string yaml) => await ApiAssert.Success<AppResponse>(await PostYamlAsync(s, yaml));

    private static string ConfigMap(string value, string name = "cfg") =>
        $"apiVersion: v1\nkind: ConfigMap\nmetadata: {{ name: {name} }}\ndata: {{ V: \"{value}\" }}";

    private const string Reference = "${{ vars.API_URL }}";

    private const string DeploymentReadingConfig = """
        apiVersion: apps/v1
        kind: Deployment
        metadata: { name: web, annotations: { note: "see ${{ vars.API_URL }}" } }
        spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx, env: [ { name: U, value: "${{ vars.API_URL }}/v1" } ], envFrom: [ { configMapRef: { name: cfg } } ] } ] } } }
        """;

    private static string DeploymentPath(Seeded s) => $"/apis/apps/v1/namespaces/{s.Ns}/deployments/web";

    private static string ConfigPath(Seeded s, string name = "cfg") => $"/api/v1/namespaces/{s.Ns}/configmaps/{name}";

    private string? Config(Seeded s, string name = "cfg", string key = "V") =>
        api.Kube.Objects.TryGetValue(ConfigPath(s, name), out var map) ? (string?)map["data"]?[key] : null;

    private string? Annotation(Seeded s, string name) =>
        (string?)api.Kube.Objects[DeploymentPath(s)]["spec"]!["template"]!["metadata"]?["annotations"]?[name];

    private static async Task<AppRunDetailResponse> RunAsync(Seeded s, Guid appId, AppRunMode mode, RunStatus expected = RunStatus.Succeeded)
    {
        var done = await AppRunTests.RunAsync(s.Ws, appId, mode);
        Assert.True(done.Run.Status == expected, done.Run.ErrorMessage);
        return done;
    }

    private static async Task<AppResponse> AppAsync(Seeded s, Guid appId) =>
        await ApiAssert.Success<AppResponse>(await s.Ws.Client.GetAsync(s.Ws.Url($"{AppEndpoints.Group}/{appId}"), Ct));

    private static async Task SetValueAsync(Seeded s, string value) =>
        await ApiAssert.Success<WorkspaceVariableResponse>(await VariableRequests.PutAsync(s.Ws, s.VariableId, value));

    private static async Task<string> LogsAsync(Seeded s, Guid runId) =>
        string.Join("\n", (await ApiAssert.Success<List<RunLogLine>>(await s.Ws.Client.GetAsync(
            s.Ws.Url($"{AppRunEndpoints.Group}/{runId}/logs?afterSeq=0"), Ct))).Select(l => l.Text));

    private async Task InScopeAsync(Func<IServiceProvider, Task> use)
    {
        using var scope = api.Services.CreateScope();
        await use(scope.ServiceProvider);
    }

    [Fact]
    public async Task Apply_ConfigMapEnvAndAnnotation_GetTheValue_RunRecordsIt()
    {
        var s = await SeedAsync();
        var app = await YamlAsync(s, ConfigMap(Reference) + "\n---\n" + DeploymentReadingConfig);
        Assert.Equal(["API_URL"], app.VariableRefs);

        var done = await RunAsync(s, app.Id, AppRunMode.Apply);

        var deployment = api.Kube.Objects[DeploymentPath(s)];
        Assert.Equal(Url, Config(s));
        Assert.Equal(Url + "/v1", (string?)deployment["spec"]!["template"]!["spec"]!["containers"]![0]!["env"]![0]!["value"]);
        Assert.Equal("see " + Url, (string?)deployment["metadata"]!["annotations"]!["note"]);
        Assert.Equal([new AppliedVariableResponse("API_URL", VariableGroup.DefaultName, Url)], done.Variables);
        Assert.Contains("Workspace variables: API_URL from default", await LogsAsync(s, done.Run.Id), StringComparison.Ordinal);
        Assert.Equal(Url, Assert.Single(Assert.Single(await VariableRequests.ListAsync(s.Ws)).UsedBy).AppliedValue);
    }

    [Fact]
    public async Task Run_HelmValues_RendererGetsValue_NotAsSensitive()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, "replicas: ${{ vars.API_URL }}");

        await RunAsync(s, app.Id, AppRunMode.Plan);

        var request = Assert.Single(api.Renderer.Requests, r => r.Namespace == s.Ns);
        Assert.Contains(Url, request.ValuesYaml, StringComparison.Ordinal);
        Assert.Empty(request.SensitiveValues!);
    }

    [Fact]
    public async Task Run_ReferenceOnlyInChartTemplate_Resolved_ThenInUse()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, FakeManifestRenderer.ChartVariableRefKey + ": API_URL");
        Assert.Empty(app.VariableRefs); // unknown until a run renders the chart

        var done = await RunAsync(s, app.Id, AppRunMode.Apply);

        Assert.Equal(Url, Config(s, FakeManifestRenderer.ChartRefConfigMapName, "v"));
        Assert.Equal(Url, Assert.Single(done.Variables).Value);
        var applied = await AppAsync(s, app.Id);
        Assert.Equal(["API_URL"], applied.VariableRefs);
        Assert.False(applied.VariablesChanged);
        await ApiAssert.Error(await VariableRequests.DeleteAsync(s.Ws, s.VariableId), HttpStatusCode.Conflict, VariableErrors.Codes.InUse);
    }

    [Fact]
    public async Task Run_ChartOwnReference_Unknown_FailsBeforePlan()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, FakeManifestRenderer.ChartVariableRefKey + ": NOPE");

        var done = await RunAsync(s, app.Id, AppRunMode.Apply, RunStatus.Failed);

        Assert.Contains("`NOPE`", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Null(Config(s, "web", "version"));
    }

    [Fact]
    public async Task ValueChange_NeedsApply_SameValueDoesNot_ChecksumFollows()
    {
        var s = await SeedAsync();
        var app = await YamlAsync(s, ConfigMap(Reference) + "\n---\n" + DeploymentReadingConfig);
        await RunAsync(s, app.Id, AppRunMode.Apply);
        var checksum = Annotation(s, RolloutStamp.VariablesChecksumAnnotation);
        await SetValueAsync(s, Url);
        Assert.False((await AppAsync(s, app.Id)).VariablesChanged);

        await RunAsync(s, app.Id, AppRunMode.Apply);
        Assert.NotNull(checksum);
        Assert.Equal(checksum, Annotation(s, RolloutStamp.VariablesChecksumAnnotation)); // nothing changed: no restart

        await SetValueAsync(s, NewUrl);
        Assert.True((await AppAsync(s, app.Id)).VariablesChanged);
        await RunAsync(s, app.Id, AppRunMode.Apply);

        Assert.Equal(NewUrl, Config(s));
        Assert.NotEqual(checksum, Annotation(s, RolloutStamp.VariablesChecksumAnnotation));
        Assert.False((await AppAsync(s, app.Id)).VariablesChanged);
    }

    /// <summary>An existing Secret keeps the cluster's values unless they come from TimeOps: a variable does.</summary>
    [Fact]
    public async Task ValueChange_InsideExistingSecret_Lands()
    {
        var s = await SeedAsync("old.example.com");
        var app = await YamlAsync(s, "apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { U: \"http://${{ vars.API_URL }}/x\" }");
        await RunAsync(s, app.Id, AppRunMode.Apply);

        await SetValueAsync(s, "new.example.com");
        await RunAsync(s, app.Id, AppRunMode.Apply);

        var data = (string?)api.Kube.Objects[$"/api/v1/namespaces/{s.Ns}/secrets/db"]["data"]!["U"];
        Assert.Equal("http://new.example.com/x", System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(data!)));
    }

    [Fact]
    public async Task Save_UnknownName_IsBadRequest_SuggestsClosest()
    {
        var s = await SeedAsync();

        var error = await ApiAssert.Error(await PostChartAsync(s, "a: ${{ vars.API_URI }}"), HttpStatusCode.BadRequest, AppErrors.Codes.VariableUnknown);

        Assert.Contains("API_URI", error.Message, StringComparison.Ordinal);
        Assert.Contains("Did you mean API_URL?", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The two namespaces never fall back to each other.</summary>
    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Save_NameHeldOnlyByTheOtherKind_IsUnknown()
    {
        var s = await SeedAsync();
        await SecretRequests.CreateAsync(s.Ws, "DB_PASSWORD", SecretValue);

        await ApiAssert.Error(await PostYamlAsync(s, ConfigMap("${{ vars.DB_PASSWORD }}")), HttpStatusCode.BadRequest, AppErrors.Codes.VariableUnknown);
        await ApiAssert.Error(await PostChartAsync(s, "a: ${{ secrets.API_URL }}"), HttpStatusCode.BadRequest, AppErrors.Codes.SecretUnknown);
    }

    [Fact]
    public async Task Save_TooManyVariables_IsBadRequest()
    {
        var s = await SeedAsync();
        var values = string.Join("\n", Enumerable.Range(0, App.MaxSecretNames + 1).Select(i => $"k{i}: ${{{{ vars.V{i} }}}}"));

        await ApiAssert.Error(await PostChartAsync(s, values), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Theory]
    [InlineData("metadata: { name: cfg, namespace: \"${{ vars.API_URL }}\" }")]
    [InlineData("metadata: { name: \"${{ vars.API_URL }}\" }")]
    [InlineData("metadata: { name: cfg }\ndata: { \"${{ vars.API_URL }}\": x }")]
    public async Task Save_ReferenceInIdentityOrKey_IsBadRequest(string rest)
    {
        var s = await SeedAsync();

        await ApiAssert.Error(await PostYamlAsync(s, "apiVersion: v1\nkind: ConfigMap\n" + rest), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    private string Database(Seeded s, string key) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(
        (string)api.Kube.Objects[$"/api/v1/namespaces/{s.Ns}/secrets/{FakeManifestRenderer.ChartDatabaseSecretName}"]["data"]![key]!));

    /// <summary>The database keeps its first password: a chart that generates another one on every render must not change the Secret.</summary>
    [Fact]
    public async Task ChartGeneratedPassword_SurvivesVariableUseAndChange_PodsRollOnlyOnChange()
    {
        var s = await SeedAsync("db.old.example.com");
        var app = await ChartAsync(s, FakeManifestRenderer.ChartDatabaseHostKey + ": ${{ vars.API_URL }}");
        await RunAsync(s, app.Id, AppRunMode.Apply);
        var password = Database(s, "password");
        var checksum = Annotation(s, RolloutStamp.VariablesChecksumAnnotation);

        await RunAsync(s, app.Id, AppRunMode.Apply);
        Assert.Equal($"postgres://app:{password}@db.old.example.com/app", Database(s, "uri"));
        Assert.NotNull(checksum);
        Assert.Equal(checksum, Annotation(s, RolloutStamp.VariablesChecksumAnnotation));

        await SetValueAsync(s, "db.new.example.com");
        await RunAsync(s, app.Id, AppRunMode.Apply);
        Assert.Equal(password, Database(s, "password"));
        Assert.Equal($"postgres://app:{password}@db.new.example.com/app", Database(s, "uri"));
        Assert.NotEqual(checksum, Annotation(s, RolloutStamp.VariablesChecksumAnnotation));
    }

    [Fact]
    public async Task ShortValue_InsideExistingPlainSecret_Lands()
    {
        var s = await SeedAsync("80");
        var app = await YamlAsync(s, "apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { U: \"port=${{ vars.API_URL }};x\" }");
        await RunAsync(s, app.Id, AppRunMode.Apply);

        await SetValueAsync(s, "81");
        await RunAsync(s, app.Id, AppRunMode.Apply);

        var data = (string?)api.Kube.Objects[$"/api/v1/namespaces/{s.Ns}/secrets/db"]["data"]!["U"];
        Assert.Equal("port=81;x", System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(data!)));
    }

    [Fact]
    public async Task Run_RenderedReferenceInName_Fails_NothingApplied()
    {
        var s = await SeedAsync();
        var app = await ChartAsync(s, FakeManifestRenderer.ChartVariableNameKey + ": API_URL");

        var done = await RunAsync(s, app.Id, AppRunMode.Apply, RunStatus.Failed);

        Assert.Contains("Nothing was applied", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("metadata.name", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Null(Config(s, "web", "version"));
    }

    [Fact]
    public async Task Run_VariableDeletedSinceSave_FailsBeforeConnecting_NamesIt()
    {
        var s = await SeedAsync();
        var app = await YamlAsync(s, ConfigMap(Reference));
        await InScopeAsync(async services =>
        {
            var variables = services.GetRequiredService<IWorkspaceVariableRepository>();
            variables.Delete((await variables.FindAsync(s.Ws.Id, s.VariableId, Ct))!);
            await variables.SaveChangesAsync(Ct);
        });
        var sessions = api.Sessions.Count;

        var done = await RunAsync(s, app.Id, AppRunMode.Plan, RunStatus.Failed);

        Assert.Contains("Variable `API_URL` no longer exists", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(sessions, api.Sessions.Count);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_GroupScopedAwaySinceSave_FailsBeforeConnecting()
    {
        var s = await SeedAsync();
        var app = await YamlAsync(s, ConfigMap(Reference));
        await InScopeAsync(async services =>
        {
            var groups = services.GetRequiredService<IVariableGroupRepository>();
            (await groups.FindAsync(s.Ws.Id, s.Ws.Id, Ct))!.Update(null, [(s.ClusterId, "*-prd", null)], "tester", DateTime.UtcNow);
            await groups.SaveChangesAsync(Ct);
        });
        var sessions = api.Sessions.Count;

        var done = await RunAsync(s, app.Id, AppRunMode.Apply, RunStatus.Failed);

        Assert.Contains("scopes", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(sessions, api.Sessions.Count);
    }

    /// <summary>The save refuses a reference in a value; written by another path, it is still only text.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_SecretReferenceForcedIntoVariable_StaysText(bool chart)
    {
        var s = await SeedAsync();
        await SecretRequests.CreateAsync(s.Ws, "DB_PASSWORD", SecretValue);
        const string evil = "${{ secrets.DB_PASSWORD }}";
        await InScopeAsync(async services =>
        {
            var variables = services.GetRequiredService<IWorkspaceVariableRepository>();
            await variables.AddAsync(new WorkspaceVariable(s.Ws.Id, s.Ws.Id, "EVIL", null, evil, "tester", DateTime.UtcNow), Ct);
            await variables.SaveChangesAsync(Ct);
        });
        var app = chart
            ? await ChartAsync(s, FakeManifestRenderer.RenderConfigMapKey + ": ${{ vars.EVIL }}\n" + FakeManifestRenderer.RenderSecretKey + ": ${{ vars.EVIL }}")
            : await YamlAsync(s, ConfigMap("${{ vars.EVIL }}"));

        var done = await RunAsync(s, app.Id, AppRunMode.Apply);

        Assert.Equal(evil, chart ? Config(s, FakeManifestRenderer.ChartConfigMapName, "v") : Config(s));
        Assert.Empty(done.SecretVersions);
        var objects = string.Join("\n", api.Kube.Objects.Where(o => o.Key.Contains(s.Ns, StringComparison.Ordinal)).Select(o => o.Value.ToJsonString()));
        Assert.DoesNotContain(SecretValue, objects, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(SecretValue)), objects, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretValue, await s.Ws.Client.GetStringAsync(s.Ws.Url($"{AppRunEndpoints.Group}/{done.Run.Id}"), Ct), StringComparison.Ordinal);
        Assert.DoesNotContain(SecretValue, await LogsAsync(s, done.Run.Id), StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_SameNameSecretAndVariable_EachItsOwn()
    {
        var s = await SeedAsync();
        await SecretRequests.CreateAsync(s.Ws, "API_URL", SecretValue);
        var app = await YamlAsync(s, ConfigMap(Reference) +
            "\n---\napiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { P: \"${{ vars.API_URL }}?p=${{ secrets.API_URL }}\" }");

        var done = await RunAsync(s, app.Id, AppRunMode.Apply);

        Assert.Equal(Url, Config(s));
        var data = (string?)api.Kube.Objects[$"/api/v1/namespaces/{s.Ns}/secrets/db"]["data"]!["P"];
        Assert.Equal($"{Url}?p={SecretValue}", System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(data!)));
        Assert.Equal(Url, Assert.Single(done.Variables).Value);
        Assert.Equal(["API_URL"], done.SecretVersions.Keys);
    }

    /// <summary>A variable is always a string: the cluster refuses it in a numeric field, and the run says so.</summary>
    [Fact]
    public async Task Run_StringInNumericField_FailsWithTheClusterMessage()
    {
        var s = await SeedAsync("3");
        // An existing namespace: the plan's dry run reaches the API before anything is written.
        api.Kube.Put($"/api/v1/namespaces/{s.Ns}", $"apiVersion: v1\nkind: Namespace\nmetadata: {{ name: {s.Ns} }}");
        api.Kube.On("PATCH", DeploymentPath(s), HttpStatusCode.BadRequest,
            """{"kind":"Status","reason":"BadRequest","message":"Deployment in version \"v1\" cannot be handled: json: cannot unmarshal string into Go struct field .spec.replicas of type int32"}""");
        var app = await YamlAsync(s, ConfigMap("x") + "\n---\n"
            + DeploymentReadingConfig.Replace("replicas: 1", "replicas: \"${{ vars.API_URL }}\"", StringComparison.Ordinal));

        var done = await RunAsync(s, app.Id, AppRunMode.Apply, RunStatus.Failed);

        Assert.Contains("spec.replicas", string.Join("\n", done.Objects.Select(o => o.Message).Append(done.Run.ErrorMessage)), StringComparison.Ordinal);
        Assert.Null(Config(s));
    }

    /// <summary>Using a variable next to a secret must not restart what only follows the secret.</summary>
    [Fact]
    public async Task Run_SecretsChecksum_SameWithAndWithoutVariables()
    {
        var s = await SeedAsync();
        await SecretRequests.CreateAsync(s.Ws, "DB_PASSWORD", SecretValue);
        string Source(string annotation) =>
            $$$"""
            apiVersion: v1
            kind: Secret
            metadata: { name: db }
            stringData: { P: "${{ secrets.DB_PASSWORD }}" }
            ---
            apiVersion: apps/v1
            kind: Deployment
            metadata: { name: web, annotations: { note: "{{{annotation}}}" } }
            spec: { replicas: 1, template: { spec: { containers: [ { name: web, image: nginx, envFrom: [ { secretRef: { name: db } } ] } ] } } }
            """;
        var app = await YamlAsync(s, Source("plain"));
        await RunAsync(s, app.Id, AppRunMode.Apply);
        var before = Annotation(s, RolloutStamp.ChecksumAnnotation);

        await ApiAssert.Success<AppResponse>(await s.Ws.Client.PutAsJsonAsync(s.Ws.Url($"{AppEndpoints.Group}/{app.Id}"),
            new UpdateAppRequest(AppSourceType.Yaml, null, null, null, null, Source(Reference), false, false, null), TestJson.Options, Ct));
        await RunAsync(s, app.Id, AppRunMode.Apply);

        Assert.NotNull(before);
        Assert.Equal(before, Annotation(s, RolloutStamp.ChecksumAnnotation));
        Assert.Null(Annotation(s, RolloutStamp.VariablesChecksumAnnotation));
    }
}
