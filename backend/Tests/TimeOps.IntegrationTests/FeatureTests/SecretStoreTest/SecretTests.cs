using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Secrets;
using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;

internal static class SecretRequests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string Url(TestWorkspace ws, string suffix = "") => ws.Url(SecretEndpoints.Group + suffix);

    public static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, string name, string value = "s3cr3t-value", string? description = null) =>
        ws.Client.PostAsJsonAsync(Url(ws), new CreateSecretRequest(name, value, description), TestJson.Options, Ct);

    public static async Task<WorkspaceSecretResponse> CreateAsync(TestWorkspace ws, string name, string value = "s3cr3t-value") =>
        await ApiAssert.Success<WorkspaceSecretResponse>(await PostAsync(ws, name, value));

    public static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, Guid id, string? value, string? description = null) =>
        ws.Client.PutAsJsonAsync(Url(ws, $"/{id}"), new UpdateSecretRequest(value, description), TestJson.Options, Ct);
}

public sealed class SecretTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<WorkspaceSecret> StoredAsync(TestWorkspace ws, Guid id)
    {
        using var scope = api.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IWorkspaceSecretRepository>().FindAsync(ws.Id, id, Ct))!;
    }

    private string Decrypt(TestWorkspace ws, string ciphertext)
    {
        using var scope = api.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ISecretProtector>().Decrypt(ciphertext, new SecretScope(ws.Id, SecretPurposes.WorkspaceSecret));
    }

    /// <summary>An application of <paramref name="ws"/> that references <paramref name="names"/> (seeded directly).</summary>
    private async Task<App> SeedAppAsync(TestWorkspace ws, string name, params string[] names)
    {
        var cluster = await ClusterRequests.CreateAsync(ws, "c-" + Guid.NewGuid().ToString("N")[..8]);
        using var scope = api.Services.CreateScope();
        var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
        var app = new App(ws.Id, cluster.Id, name, "apps", AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", null, null,
            false, false, App.DefaultTimeoutSeconds, "tester", DateTime.UtcNow);
        app.SetSecrets(names, null, []);
        await apps.AddAsync(app, Ct);
        await apps.SaveChangesAsync(Ct);
        return app;
    }

    [Fact]
    public async Task Create_NormalizesName()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var secret = await SecretRequests.CreateAsync(ws, " db-password ");

        Assert.Equal("DB_PASSWORD", secret.Name);
        Assert.Equal(1, secret.Version);
        Assert.Empty(secret.UsedBy);
    }

    [Theory]
    [InlineData("1KEY")]
    [InlineData("mật_khẩu")]
    [InlineData("   ")]
    public async Task Create_InvalidName_IsBadRequest(string name)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await SecretRequests.PostAsync(ws, name), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_NormalizedCollision_IsConflict()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SecretRequests.CreateAsync(ws, "DB_PASSWORD");

        await ApiAssert.Error(await SecretRequests.PostAsync(ws, "db-password"), HttpStatusCode.Conflict, SecretErrors.Codes.NameTaken);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_StoresOnlyCiphertext_ValueNeverReturned()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var response = await SecretRequests.PostAsync(ws, "API_KEY", "top-secret-123");
        var raw = await response.Content.ReadAsStringAsync(Ct);
        var list = await ws.Client.GetStringAsync(SecretRequests.Url(ws), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("top-secret-123", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("top-secret-123", list, StringComparison.Ordinal);
        Assert.DoesNotContain("\"value", raw, StringComparison.OrdinalIgnoreCase);
        var secret = (await ApiAssert.Success<List<WorkspaceSecretResponse>>(await ws.Client.GetAsync(SecretRequests.Url(ws), Ct))).Single();
        var stored = await StoredAsync(ws, secret.Id);
        Assert.StartsWith(DataProtectionScheme.Prefix, stored.ValueCiphertext, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_ValueKeptByteExact()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        const string value = " p@ss w0rd ẩ\r\n-----END KEY-----\n";

        var secret = await SecretRequests.CreateAsync(ws, "KEY", value);

        Assert.Equal(value, Decrypt(ws, (await StoredAsync(ws, secret.Id)).ValueCiphertext), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Create_ValueOverByteLimit_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var value = new string('ệ', WorkspaceSecret.ValueMaxBytes / 3 + 1);

        await ApiAssert.Error(await SecretRequests.PostAsync(ws, "BIG", value), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_EmptyValue_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await SecretRequests.PostAsync(ws, "EMPTY", ""), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task SetValue_BumpsVersion_DescriptionOnlyDoesNot()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var secret = await SecretRequests.CreateAsync(ws, "TOKEN", "first-value");

        var described = await ApiAssert.Success<WorkspaceSecretResponse>(await SecretRequests.PutAsync(ws, secret.Id, null, "the token"));
        var changed = await ApiAssert.Success<WorkspaceSecretResponse>(await SecretRequests.PutAsync(ws, secret.Id, "second-value"));

        Assert.Equal((1, "the token"), (described.Version, described.Description));
        Assert.Equal(2, changed.Version);
        Assert.Equal("second-value", Decrypt(ws, (await StoredAsync(ws, secret.Id)).ValueCiphertext));
    }

    [Fact]
    public async Task UnknownSecret_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var id = Guid.CreateVersion7();

        await ApiAssert.Error(await SecretRequests.PutAsync(ws, id, "x-value"), HttpStatusCode.NotFound, SecretErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{id}"), Ct), HttpStatusCode.NotFound, SecretErrors.Codes.NotFound);
    }

    [Fact]
    public async Task List_UsedBy_And_DeleteInUse_IsConflictNamingApps()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var used = await SecretRequests.CreateAsync(ws, "DB_PASSWORD");
        var free = await SecretRequests.CreateAsync(ws, "UNUSED");
        await SeedAppAsync(ws, "api", "DB_PASSWORD");
        await SeedAppAsync(ws, "worker", "DB_PASSWORD", "OTHER");

        var list = await ApiAssert.Success<List<WorkspaceSecretResponse>>(await ws.Client.GetAsync(SecretRequests.Url(ws), Ct));
        var error = await ApiAssert.Error(await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{used.Id}"), Ct), HttpStatusCode.Conflict,
            SecretErrors.Codes.InUse);

        Assert.Equal(["DB_PASSWORD", "UNUSED"], list.Select(s => s.Name));
        Assert.Equal(["api", "worker"], list[0].UsedBy.Select(u => u.AppName));
        Assert.Contains("api", error.Message, StringComparison.Ordinal);
        Assert.Contains("worker", error.Message, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(SecretRequests.Url(ws, $"/{free.Id}"), Ct)).StatusCode);
    }
}
