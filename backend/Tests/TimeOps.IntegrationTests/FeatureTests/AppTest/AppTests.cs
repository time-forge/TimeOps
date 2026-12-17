using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Clusters;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

public sealed class AppTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Manifest = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: web-config }\ndata: { a: b }";

    internal static CreateAppRequest Chart(Guid clusterId, string name = "web", string ns = "apps", string? version = "15.0.0",
        string? values = "replicaCount: 2") =>
        new(clusterId, name, ns, AppSourceType.HelmRepo, "https://charts.bitnami.com/bitnami", "nginx", version, values, null, false, false, null);

    internal static CreateAppRequest Yaml(Guid clusterId, string name = "cfg", string yaml = Manifest) =>
        new(clusterId, name, "apps", AppSourceType.Yaml, null, null, null, null, yaml, false, false, null);

    internal static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, CreateAppRequest request) =>
        ws.Client.PostAsJsonAsync(ws.Url(AppEndpoints.Group), request, TestJson.Options, Ct);

    internal static async Task<AppResponse> CreateAsync(TestWorkspace ws, CreateAppRequest request) =>
        await ApiAssert.Success<AppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(AppEndpoints.Group), request, TestJson.Options, Ct));

    private static string ById(TestWorkspace ws, Guid id) => ws.Url($"{AppEndpoints.Group}/{id}");

    private async Task<(TestWorkspace Ws, Guid ClusterId)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        return (ws, (await ClusterRequests.CreateAsync(ws)).Id);
    }

    [Fact]
    public async Task Create_HelmRepo_ReturnsApplication()
    {
        var (ws, clusterId) = await SeedAsync();

        var app = await CreateAsync(ws, Chart(clusterId));

        Assert.Equal(("web", "apps", AppSourceType.HelmRepo, "nginx", "15.0.0"), (app.Name, app.Namespace, app.SourceType, app.Chart, app.Version));
        Assert.Equal("prod", app.ClusterName);
        Assert.Equal(0, app.Revision);
        Assert.Equal(300, app.TimeoutSeconds);
        Assert.Equal("replicaCount: 2", app.ValuesYaml);
        var got = await ApiAssert.Success<AppResponse>(await ws.Client.GetAsync(ById(ws, app.Id), Ct));
        Assert.Equal(app.Id, got.Id);
    }

    [Fact]
    public async Task Create_OciAndYaml_AreAccepted()
    {
        var (ws, clusterId) = await SeedAsync();

        var oci = await CreateAsync(ws, new CreateAppRequest(clusterId, "redis", "data", AppSourceType.Oci, "oci://registry-1.docker.io/bitnamicharts/redis",
            null, "20.1.0", null, null, true, true, 600));
        var yaml = await CreateAsync(ws, Yaml(clusterId));

        Assert.Equal((true, true, 600), (oci.AdoptExisting, oci.OverwriteSecrets, oci.TimeoutSeconds));
        Assert.Equal(Manifest, yaml.Yaml);
        Assert.Null(yaml.Chart);
    }

    [Theory]
    [InlineData("Web", "apps", "name")]
    [InlineData("web_app", "apps", "name")]
    [InlineData("web\n", "apps", "name")]
    [InlineData("--debug", "apps", "name")]
    [InlineData("web", "apps\n", "namespace")]
    [InlineData("web", "Apps", "namespace")]
    [InlineData("web", "", "namespace")]
    public async Task Create_BadNameOrNamespace_IsValidationError(string name, string ns, string field)
    {
        var (ws, clusterId) = await SeedAsync();

        var error = await ApiAssert.Error(await PostAsync(ws, Chart(clusterId, name, ns)), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Contains(field, error.Details!.Keys);
    }

    [Theory]
    [InlineData(null, "version")]
    [InlineData("latest", "version")]
    public async Task Create_ChartWithoutPinnedVersion_IsValidationError(string? version, string field)
    {
        var (ws, clusterId) = await SeedAsync();

        var error = await ApiAssert.Error(await PostAsync(ws, Chart(clusterId, version: version)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);

        Assert.Contains(field, error.Details!.Keys);
    }

    [Theory]
    [InlineData("--set-file=leak=/etc/passwd")]
    [InlineData("nginx; id")]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("nginx\n--debug")]
    [InlineData("../chart")]
    [InlineData("https://evil.example/chart.tgz")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task CreateOrUpdate_HostileChartName_IsValidationErrorAtTheChart(string chart)
    {
        var (ws, clusterId) = await SeedAsync();
        var valid = Chart(clusterId);
        var app = await CreateAsync(ws, valid);

        var created = await ApiAssert.Error(await PostAsync(ws, valid with { Name = "other", Chart = chart }), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        var updated = await ApiAssert.Error(await ws.Client.PutAsJsonAsync(ws.Url($"{AppEndpoints.Group}/{app.Id}"),
                new UpdateAppRequest(AppSourceType.HelmRepo, valid.RepoUrl, chart, valid.Version, null, null, false, false, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Contains("chart", created.Details!.Keys);
        Assert.Contains("chart", updated.Details!.Keys);
    }

    [Theory]
    [InlineData("- a\n- b")]
    [InlineData("key: [unclosed")]
    public async Task Create_ValuesNotAMapping_IsValidationError(string values)
    {
        var (ws, clusterId) = await SeedAsync();

        var error = await ApiAssert.Error(await PostAsync(ws, Chart(clusterId, values: values)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);

        Assert.Contains("valuesYaml", error.Details!.Keys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("kind: ConfigMap\nmetadata: { name: a }")]
    [InlineData("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: [x }")]
    public async Task Create_YamlSourceInvalid_IsValidationError(string yaml)
    {
        var (ws, clusterId) = await SeedAsync();

        var error = await ApiAssert.Error(await PostAsync(ws, Yaml(clusterId, yaml: yaml)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);

        Assert.Contains("yaml", error.Details!.Keys);
    }

    [Fact]
    public async Task Create_DuplicateInClusterNamespace_IsConflict_OtherNamespaceIsOk()
    {
        var (ws, clusterId) = await SeedAsync();
        await CreateAsync(ws, Chart(clusterId));

        await ApiAssert.Error(await PostAsync(ws, Chart(clusterId)), HttpStatusCode.Conflict, AppErrors.Codes.NameTaken);
        await CreateAsync(ws, Chart(clusterId, ns: "other"));
    }

    [Fact]
    public async Task Create_UnknownCluster_IsNotFound()
    {
        var (ws, _) = await SeedAsync();

        await ApiAssert.Error(await PostAsync(ws, Chart(Guid.CreateVersion7())), HttpStatusCode.NotFound, ClusterErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Update_ChangesSourceAndValues()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await CreateAsync(ws, Chart(clusterId));

        var updated = await ApiAssert.Success<AppResponse>(await ws.Client.PutAsJsonAsync(ById(ws, app.Id),
            new UpdateAppRequest(AppSourceType.HelmRepo, "https://charts.bitnami.com/bitnami", "nginx", "16.0.0", "replicaCount: 3", null, true, false, 120),
            TestJson.Options, Ct));

        Assert.Equal(("16.0.0", "replicaCount: 3", true, 120), (updated.Version, updated.ValuesYaml, updated.AdoptExisting, updated.TimeoutSeconds));
        Assert.Equal(("web", "apps"), (updated.Name, updated.Namespace));
    }

    [Fact]
    public async Task List_PagesFiltersAndSorts()
    {
        var (ws, prod) = await SeedAsync();
        var other = (await ClusterRequests.CreateAsync(ws, "other")).Id;
        await CreateAsync(ws, Chart(prod, "web"));
        await CreateAsync(ws, Chart(prod, "api"));
        await CreateAsync(ws, Chart(other, "worker"));

        var byCluster = await ApiAssert.Success<PagedResponse<AppSummaryResponse>>(
            await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}?clusterId={prod}"), Ct));
        var page = await ApiAssert.Success<PagedResponse<AppSummaryResponse>>(
            await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}?sortBy=name&sortDesc=true&pageSize=2&page=1"), Ct));
        var searched = await ApiAssert.Success<PagedResponse<AppSummaryResponse>>(
            await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}?search=WORK"), Ct));

        Assert.Equal(["api", "web"], byCluster.Items.Select(a => a.Name));
        Assert.Equal(3, page.Total);
        Assert.Equal(["worker", "web"], page.Items.Select(a => a.Name));
        Assert.Equal(["worker"], searched.Items.Select(a => a.Name));
        Assert.Equal("other", searched.Items[0].ClusterName);
    }

    [Fact]
    public async Task Delete_NeverApplied_Deletes()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await CreateAsync(ws, Chart(clusterId));

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ById(ws, app.Id), Ct)).StatusCode);
        await ApiAssert.Error(await ws.Client.GetAsync(ById(ws, app.Id), Ct), HttpStatusCode.NotFound, AppErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Delete_AfterApply_IsConflict_UnlessForget()
    {
        var (ws, clusterId) = await SeedAsync();
        var app = await CreateAsync(ws, Chart(clusterId));
        using (var scope = api.Services.CreateScope())
        {
            var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
            var entity = await apps.FindAsync(ws.Id, app.Id, Ct);
            entity!.RecordApply(1, """[{"apiVersion":"v1","kind":"ConfigMap","namespace":"apps","name":"a"}]""", 1, DateTime.UtcNow);
            await apps.SaveChangesAsync(Ct);
        }

        await ApiAssert.Error(await ws.Client.DeleteAsync(ById(ws, app.Id), Ct), HttpStatusCode.Conflict, AppErrors.Codes.NotUninstalled);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ById(ws, app.Id) + "?forget=true", Ct)).StatusCode);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherWorkspace_IsNotFound()
    {
        var (ws, clusterId) = await SeedAsync();
        var other = await TestWorkspace.CreateAsync(api);
        var app = await CreateAsync(ws, Chart(clusterId));

        await ApiAssert.Error(await other.Client.GetAsync(ById(other, app.Id), Ct), HttpStatusCode.NotFound, AppErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.DeleteAsync(ById(other, app.Id), Ct), HttpStatusCode.NotFound, AppErrors.Codes.NotFound);
        await ApiAssert.Error(await PostAsync(other, Chart(clusterId)), HttpStatusCode.NotFound, ClusterErrors.Codes.NotFound);
    }
}
