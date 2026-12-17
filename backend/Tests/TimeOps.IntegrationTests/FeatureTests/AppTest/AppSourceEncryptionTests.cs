using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>Application YAML / values are stored only as ciphertext and come back byte for byte.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class AppSourceEncryptionTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Plaintext fragments of <see cref="SourceFormats"/> that must never appear in the database.</summary>
    private static readonly string[] SecretFragments = ["c3VwZXItc2VjcmV0", "p@ss:w0rd", "p@ss w0rd"];

    private async Task<(TestWorkspace Ws, Guid ClusterId)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        return (ws, (await ClusterRequests.CreateAsync(ws)).Id);
    }

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..12];

    private static CreateAppRequest YamlApp(Guid clusterId, string yaml, string? ns = null) =>
        new(clusterId, "web", ns ?? Ns(), AppSourceType.Yaml, null, null, null, null, yaml, false, false, null);

    private static CreateAppRequest ChartApp(Guid clusterId, string? values) =>
        new(clusterId, "web", Ns(), AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", values, null, false, false, null);

    private static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, CreateAppRequest request) =>
        ws.Client.PostAsJsonAsync(ws.Url(AppEndpoints.Group), request, TestJson.Options, Ct);

    private static async Task<AppResponse> GetAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<AppResponse>(await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{appId}"), Ct));

    private async Task<TimeOps.Domains.Entities.App> StoredAsync(TestWorkspace ws, Guid appId)
    {
        using var scope = api.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IAppRepository>().FindAsync(ws.Id, appId, Ct))!;
    }

    private static void AssertCiphertext(string? stored)
    {
        Assert.NotNull(stored);
        Assert.StartsWith(DataProtectionScheme.Prefix, stored, StringComparison.Ordinal);
        foreach (var fragment in SecretFragments) Assert.DoesNotContain(fragment, stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_StoresOnlyCiphertext()
    {
        var (ws, clusterId) = await SeedAsync();
        var yamlApp = await AppTests.CreateAsync(ws, YamlApp(clusterId, SourceFormats.Manifests["secret"]));
        var chartApp = await AppTests.CreateAsync(ws, ChartApp(clusterId, SourceFormats.Values));

        var storedYaml = await StoredAsync(ws, yamlApp.Id);
        var storedChart = await StoredAsync(ws, chartApp.Id);

        AssertCiphertext(storedYaml.YamlCiphertext);
        Assert.Null(storedYaml.ValuesCiphertext);
        AssertCiphertext(storedChart.ValuesCiphertext);
        Assert.Null(storedChart.YamlCiphertext);
    }

    [Theory]
    [MemberData(nameof(SourceFormats.ManifestNames), MemberType = typeof(SourceFormats))]
    public async Task Create_Get_RoundTripsEveryFormat(string format)
    {
        var (ws, clusterId) = await SeedAsync();
        var yaml = SourceFormats.Manifests[format];

        var created = await AppTests.CreateAsync(ws, YamlApp(clusterId, yaml));

        Assert.Equal(yaml, created.Yaml, StringComparer.Ordinal);
        Assert.Equal(yaml, (await GetAsync(ws, created.Id)).Yaml, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Update_Values_RoundTripsExactly_AndStaysEncrypted()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await AppTests.CreateAsync(ws, ChartApp(clusterId, "replicaCount: 1"));

        var updated = await ApiAssert.Success<AppResponse>(await ws.Client.PutAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{app.Id}"),
            new UpdateAppRequest(AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", SourceFormats.Values, null, false, false, null),
            TestJson.Options, Ct));

        Assert.Equal(SourceFormats.Values, updated.ValuesYaml, StringComparer.Ordinal);
        Assert.Equal(SourceFormats.Values, (await GetAsync(ws, app.Id)).ValuesYaml, StringComparer.Ordinal);
        AssertCiphertext((await StoredAsync(ws, app.Id)).ValuesCiphertext);
    }

    [Theory]
    [MemberData(nameof(SourceFormats.ManifestNames), MemberType = typeof(SourceFormats))]
    public async Task Run_RendersExactYaml_SnapshotEncrypted(string format)
    {
        var (ws, clusterId) = await SeedAsync();
        var yaml = SourceFormats.Manifests[format];
        var app = await AppTests.CreateAsync(ws, YamlApp(clusterId, yaml));

        var done = await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(yaml, done.Snapshot.Yaml, StringComparer.Ordinal);
        Assert.Contains(api.Renderer.Requests, r => r.Namespace == app.Namespace && string.Equals(r.Yaml, yaml, StringComparison.Ordinal));
        using var scope = api.Services.CreateScope();
        var run = await scope.ServiceProvider.GetRequiredService<IAppRepository>().FindRunAsync(ws.Id, done.Run.Id, Ct);
        Assert.StartsWith(DataProtectionScheme.Prefix, run!.YamlCiphertext, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_ChartValues_ReachRendererExactly()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await AppTests.CreateAsync(ws, ChartApp(clusterId, SourceFormats.Values));

        var done = await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains(api.Renderer.Requests, r => r.Namespace == app.Namespace && string.Equals(r.ValuesYaml, SourceFormats.Values, StringComparison.Ordinal));
        Assert.Equal(SourceFormats.Values, done.Snapshot.ValuesYaml, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Yaml_OverByteLimit_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();
        // Fewer characters than the limit, more bytes: 3-byte characters in a comment.
        var yaml = AppRunTests.ConfigMap() + "\n# " + new string('ệ', TimeOps.Domains.Entities.App.YamlMaxBytes / 3 + 10);
        Assert.True(yaml.Length < TimeOps.Domains.Entities.App.YamlMaxBytes);

        await ApiAssert.Error(await PostAsync(ws, YamlApp(clusterId, yaml)), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_LargestAllowedYaml_IsStoredAndReturned()
    {
        var (ws, clusterId) = await SeedAsync();
        var head = AppRunTests.ConfigMap() + "\n# ";
        var fill = (TimeOps.Domains.Entities.App.YamlMaxBytes - Encoding.UTF8.GetByteCount(head)) / 3;
        var yaml = head + new string('ệ', fill);
        Assert.InRange(Encoding.UTF8.GetByteCount(yaml), TimeOps.Domains.Entities.App.YamlMaxBytes - 2, TimeOps.Domains.Entities.App.YamlMaxBytes);

        var created = await AppTests.CreateAsync(ws, YamlApp(clusterId, yaml));

        Assert.Equal(yaml, (await GetAsync(ws, created.Id)).Yaml, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Values_OverByteLimit_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();
        var values = "note: \"" + new string('ệ', TimeOps.Domains.Entities.App.ValuesMaxBytes / 3 + 10) + "\"";

        await ApiAssert.Error(await PostAsync(ws, ChartApp(clusterId, values)), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Yaml_LoneSurrogate_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();
        var body = "{\"clusterId\":\"" + clusterId + "\",\"name\":\"web\",\"namespace\":\"" + Ns() + "\",\"sourceType\":\"yaml\","
                   + "\"yaml\":\"apiVersion: v1\\nkind: ConfigMap\\nmetadata: { name: x }\\ndata: { a: \\\"\\ud800\\\" }\"}";

        var response = await ws.Client.PostAsync(ws.Url(AppEndpoints.Group), new StringContent(body, Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>Overwrites the stored ciphertext as a replaced key ring would leave it (or plaintext written before encryption).</summary>
    private async Task CorruptAsync(TestWorkspace ws, Guid appId, bool yaml, bool values, string stored = Garbage)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        var apps = db.Set<TimeOps.Domains.Entities.App>().Where(a => a.WorkspaceId == ws.Id && a.Id == appId);
        if (yaml) await apps.ExecuteUpdateAsync(u => u.SetProperty(a => a.YamlCiphertext, stored), Ct);
        if (values) await apps.ExecuteUpdateAsync(u => u.SetProperty(a => a.ValuesCiphertext, stored), Ct);
    }

    private const string Garbage = DataProtectionScheme.Prefix + "not-a-valid-payload";

    [Fact]
    public async Task Get_UndecryptableYaml_ReturnsAppFlaggedWithoutSource()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await AppTests.CreateAsync(ws, YamlApp(clusterId, AppRunTests.ConfigMap()));
        await CorruptAsync(ws, app.Id, yaml: true, values: false);

        var got = await GetAsync(ws, app.Id);

        Assert.True(got.SourceUnreadable);
        Assert.Null(got.Yaml);
        Assert.Equal(app.Name, got.Name);
    }

    [Fact]
    public async Task Get_PlaintextWrittenBeforeEncryption_ReturnsAppFlaggedWithoutSource()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await AppTests.CreateAsync(ws, YamlApp(clusterId, AppRunTests.ConfigMap()));
        await CorruptAsync(ws, app.Id, yaml: true, values: false, stored: AppRunTests.ConfigMap());

        var got = await GetAsync(ws, app.Id);

        Assert.True(got.SourceUnreadable);
        Assert.Null(got.Yaml);
    }

    [Fact]
    public async Task Get_UndecryptableValuesOnly_ReturnsAppFlaggedWithoutSource()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await AppTests.CreateAsync(ws, ChartApp(clusterId, SourceFormats.Values));
        await CorruptAsync(ws, app.Id, yaml: false, values: true);

        var got = await GetAsync(ws, app.Id);

        Assert.True(got.SourceUnreadable);
        Assert.Null(got.ValuesYaml);
    }

    [Fact]
    public async Task Update_AfterUndecryptableSource_PastedAgain_IsReadable()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await AppTests.CreateAsync(ws, YamlApp(clusterId, AppRunTests.ConfigMap()));
        await CorruptAsync(ws, app.Id, yaml: true, values: false);

        var updated = await ApiAssert.Success<AppResponse>(await ws.Client.PutAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{app.Id}"),
            new UpdateAppRequest(AppSourceType.Yaml, null, null, null, null, AppRunTests.ConfigMap(value: "2"), false, false, null), TestJson.Options, Ct));

        Assert.False(updated.SourceUnreadable);
        Assert.Equal(AppRunTests.ConfigMap(value: "2"), (await GetAsync(ws, app.Id)).Yaml, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Run_UndecryptableSource_FailsWithoutRendering_DetailFlagged()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await AppTests.CreateAsync(ws, YamlApp(clusterId, AppRunTests.ConfigMap()));
        await CorruptAsync(ws, app.Id, yaml: true, values: false);

        var done = await AppRunTests.RunAsync(ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("could not be decrypted", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("not-a-valid-payload", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.True(done.Snapshot.SourceUnreadable);
        Assert.Null(done.Snapshot.Yaml);
        Assert.DoesNotContain(api.Renderer.Requests, r => r.Namespace == app.Namespace);
    }

    [Fact]
    public async Task Validate_LoneSurrogate_IsRefusedByTheRule()
    {
        // The HTTP JSON reader already refuses "\ud800"; the rule protects direct service callers (CLI).
        using var scope = api.Services.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<FluentValidation.IValidator<CreateAppRequest>>();
        var request = YamlApp(Guid.CreateVersion7(), AppRunTests.ConfigMap() + "\n# \ud800");

        var result = await validator.ValidateAsync(request, Ct);

        Assert.Contains(result.Errors, e => e.PropertyName == "Yaml" && e.ErrorMessage.Contains("surrogate", StringComparison.Ordinal));
    }
}
