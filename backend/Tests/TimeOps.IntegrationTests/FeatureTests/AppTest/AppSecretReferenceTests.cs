using System.Net;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>Applications reference workspace secrets: validated and recorded on save.</summary>
public sealed class AppSecretReferenceTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private async Task<(TestWorkspace Ws, Guid ClusterId)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SecretRequests.CreateAsync(ws, "DB_PASSWORD");
        return (ws, (await ClusterRequests.CreateAsync(ws)).Id);
    }

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..12];

    internal static CreateAppRequest Chart(Guid clusterId, string values, string? managedName = null, IReadOnlyList<string>? managedKeys = null) =>
        new(clusterId, "web", Ns(), AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", values, null, false, false, null,
            managedName, managedKeys);

    internal static CreateAppRequest Yaml(Guid clusterId, string yaml) =>
        new(clusterId, "web", Ns(), AppSourceType.Yaml, null, null, null, null, yaml, false, false, null);

    [Fact]
    public async Task Create_ValuesReference_StoresRefs()
    {
        var (ws, clusterId) = await SeedAsync();

        var app = await AppTests.CreateAsync(ws, Chart(clusterId, "auth:\n  password: ${{ secrets.DB_PASSWORD }}"));

        Assert.Equal(["DB_PASSWORD"], app.SecretRefs);
        Assert.False(app.SecretsChanged);
    }

    [Fact]
    public async Task Create_UnknownSecret_IsBadRequestWithSuggestion()
    {
        var (ws, clusterId) = await SeedAsync();

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, "p: ${{ secrets.DB_PASSWRD }}")),
            HttpStatusCode.BadRequest, AppErrors.Codes.SecretUnknown);

        Assert.Contains("DB_PASSWRD", error.Message, StringComparison.Ordinal);
        Assert.Contains("DB_PASSWORD", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("${{ DB_PASSWORD }}")]
    [InlineData("${{ secret.DB_PASSWORD }}")]
    [InlineData("${{ secrets.db-password }}")]
    public async Task Create_WrongSpelling_IsBadRequestOnValues(string placeholder)
    {
        var (ws, clusterId) = await SeedAsync();

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, $"p: \"{placeholder}\"")),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Contains("${{ secrets.DB_PASSWORD }}", Assert.Single(error.Details!["valuesYaml"]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_YamlPlaceholderInDeploymentEnv_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, Yaml(clusterId, """
            apiVersion: apps/v1
            kind: Deployment
            metadata: { name: web }
            spec: { template: { spec: { containers: [ { name: web, image: nginx, env: [ { name: P, value: "${{ secrets.DB_PASSWORD }}" } ] } ] } } }
            """)), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);

        Assert.Contains("stringData", Assert.Single(error.Details!["yaml"]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_YamlSecretStringData_StoresRefs()
    {
        var (ws, clusterId) = await SeedAsync();

        var app = await AppTests.CreateAsync(ws, Yaml(clusterId,
            "apiVersion: v1\nkind: Secret\nmetadata: { name: db }\nstringData: { P: \"${{ secrets.DB_PASSWORD }}\" }"));

        Assert.Equal(["DB_PASSWORD"], app.SecretRefs);
    }

    [Fact]
    public async Task Create_ManagedSecret_DefaultName_RefsIncludeKeys()
    {
        var (ws, clusterId) = await SeedAsync();

        var app = await AppTests.CreateAsync(ws, Chart(clusterId, "existingSecret: web-secrets", managedKeys: ["DB_PASSWORD"]));

        Assert.Equal("web-secrets", app.ManagedSecretName);
        Assert.Equal(["DB_PASSWORD"], app.ManagedSecretKeys);
        Assert.Equal(["DB_PASSWORD"], app.SecretRefs);
    }

    [Fact]
    public async Task Create_ManagedSecret_UnknownKey_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();

        await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, "a: 1", managedKeys: ["NOPE"])), HttpStatusCode.BadRequest,
            AppErrors.Codes.SecretUnknown);
    }

    [Fact]
    public async Task Create_ManagedSecret_NonCanonicalKey_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();

        await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, "a: 1", "web-secrets", ["db-password"])), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task DeleteSecret_ReferencedByApp_IsConflict()
    {
        var (ws, clusterId) = await SeedAsync();
        await AppTests.CreateAsync(ws, Chart(clusterId, "p: ${{ secrets.DB_PASSWORD }}"));
        var secret = (await ApiAssert.Success<List<TimeOps.Contracts.Secrets.WorkspaceSecretResponse>>(
            await ws.Client.GetAsync(SecretRequests.Url(ws), TestContext.Current.CancellationToken))).Single();

        await ApiAssert.Error(await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{secret.Id}"), TestContext.Current.CancellationToken),
            HttpStatusCode.Conflict, TimeOps.Application.Features.Secrets.SecretErrors.Codes.InUse);
    }

    private static string LongName(int i) => "K" + i.ToString("D3") + new string('X', 96);

    [Fact]
    public async Task Create_ManagedKeysOverColumn_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();
        var keys = Enumerable.Range(0, 50).Select(LongName).ToList();

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, "a: 1", managedKeys: keys)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);

        Assert.True(error.Details!.ContainsKey("managedSecretKeys"));
    }

    [Fact]
    public async Task Create_ReferencesOverColumn_IsBadRequest()
    {
        var (ws, clusterId) = await SeedAsync();
        var names = Enumerable.Range(0, 50).Select(LongName).ToList();
        foreach (var name in names) await SecretRequests.CreateAsync(ws, name);
        var values = string.Join("\n", names.Select((n, i) => $"k{i}: ${{{{ secrets.{n} }}}}"));

        var error = await ApiAssert.Error(await AppTests.PostAsync(ws, Chart(clusterId, values)), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);

        Assert.True(error.Details!.ContainsKey("valuesYaml"));
    }
}
