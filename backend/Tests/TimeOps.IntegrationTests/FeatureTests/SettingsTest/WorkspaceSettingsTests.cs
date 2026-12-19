using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Settings;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ApiTokenTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.SettingsTest;

/// <summary>Workspace settings (spec 2026-12-08-settings-table-design): the navigation section and the shared settings table.</summary>
public sealed class WorkspaceSettingsTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(TestWorkspace ws) => ws.Url(WorkspaceSettingsEndpoints.Group + WorkspaceSettingsEndpoints.Navigation);

    private static async Task<NavigationSettingsResponse> GetAsync(TestWorkspace ws, HttpClient? client = null) =>
        await ApiAssert.Success<NavigationSettingsResponse>(await (client ?? ws.Client).GetAsync(Url(ws), Ct));

    private static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, RuntimeMode mode, Guid? token = null, HttpClient? client = null) =>
        (client ?? ws.Client).PutAsJsonAsync(Url(ws), new UpdateNavigationSettingsRequest(mode, token), TestJson.Options, Ct);

    private static async Task<NavigationSettingsResponse> SaveAsync(TestWorkspace ws, RuntimeMode mode, Guid? token = null) =>
        await ApiAssert.Success<NavigationSettingsResponse>(await PutAsync(ws, mode, token));

    private async Task<Setting?> RowAsync(Guid workspaceId)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<Setting>().AsNoTracking()
            .SingleOrDefaultAsync(s => s.WorkspaceId == workspaceId && s.Key == SettingSections.Navigation.Key, Ct);
    }

    [Fact]
    public async Task Get_NothingSaved_ReturnsDefaultsWithoutToken()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var navigation = await GetAsync(ws);

        Assert.Equal(RuntimeMode.Docker, navigation.RuntimeMode);
        Assert.Null(navigation.ChangeToken);
    }

    [Fact]
    public async Task Put_SavesOneRow_AsJson()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var saved = await SaveAsync(ws, RuntimeMode.Docker);
        var changed = await SaveAsync(ws, RuntimeMode.Kubernetes, saved.ChangeToken);

        Assert.Equal(RuntimeMode.Kubernetes, (await GetAsync(ws)).RuntimeMode);
        Assert.NotEqual(saved.ChangeToken, changed.ChangeToken);
        var row = await RowAsync(ws.Id);
        Assert.NotNull(row);
        Assert.Equal("{\"runtimeMode\":\"kubernetes\"}", row.Value);
        Assert.Equal(changed.ChangeToken, row.ChangeToken);
    }

    [Fact]
    public async Task Put_StaleToken_ReturnsConflict_AndKeepsNewerValue()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var first = await SaveAsync(ws, RuntimeMode.Docker);
        await SaveAsync(ws, RuntimeMode.Kubernetes, first.ChangeToken); // someone else saved since "first" was read

        await ApiAssert.Error(await PutAsync(ws, RuntimeMode.All, first.ChangeToken), HttpStatusCode.Conflict, CommonErrors.Codes.ConcurrencyConflict);

        Assert.Equal(RuntimeMode.Kubernetes, (await GetAsync(ws)).RuntimeMode);
    }

    [Fact]
    public async Task Put_WithoutToken_LastSaveWins()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SaveAsync(ws, RuntimeMode.Docker);

        Assert.Equal(RuntimeMode.All, (await SaveAsync(ws, RuntimeMode.All)).RuntimeMode);
    }

    [Fact]
    public async Task Put_ModeAsJsonString_IsSnakeCase()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var response = await ws.Client.PutAsync(Url(ws), JsonContent.Create(new { runtimeMode = "kubernetes" }), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"runtimeMode\":\"kubernetes\"", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Put_UnknownMode_ReturnsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(ws, (RuntimeMode)42)).StatusCode);
    }

    /// <summary>A section read in the wrong scope would read (or write) another row: a programming error, refused at once.</summary>
    [Fact]
    public async Task Section_InTheWrongScope_Throws()
    {
        using var scope = api.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISettingValueService>();

        await Assert.ThrowsAsync<ArgumentException>(() => settings.GetAsync(SettingSections.Navigation, null, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => settings.GetAsync(SettingSections.TwoFactor, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task UnknownWorkspace_ReturnsNotFound()
    {
        var client = await api.CreateSignedInClientAsync();
        var url = $"{TestWorkspace.Route}/{Guid.NewGuid()}{WorkspaceSettingsEndpoints.Group}{WorkspaceSettingsEndpoints.Navigation}";

        await ApiAssert.Error(await client.GetAsync(url, Ct), HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
        await ApiAssert.Error(await client.PutAsJsonAsync(url, new UpdateNavigationSettingsRequest(RuntimeMode.Docker), TestJson.Options, Ct),
            HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OnlyAdminsOfTheWorkspace_CanChange_EveryoneReads()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SaveAsync(ws, RuntimeMode.Docker);
        var other = await TestWorkspace.CreateAsync(api);
        var (userAccount, user) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, userAccount.Id, WorkspaceRoles.User);
        var (adminAccount, admin) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await ws.AddMemberAsync(api, adminAccount.Id, WorkspaceRoles.Admin);
        var (foreignAccount, foreignAdmin) = await ApiTokenRequests.CreateSignedInUserAsync(api);
        await other.AddMemberAsync(api, foreignAccount.Id, WorkspaceRoles.Admin);

        Assert.Equal(RuntimeMode.Docker, (await GetAsync(ws, user)).RuntimeMode);
        await ApiAssert.Error(await PutAsync(ws, RuntimeMode.All, client: user), HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
        await ApiAssert.Error(await PutAsync(ws, RuntimeMode.All, client: foreignAdmin), HttpStatusCode.NotFound, WorkspaceErrors.Codes.NotFound);
        Assert.Equal(RuntimeMode.Docker, (await GetAsync(ws)).RuntimeMode);
        Assert.Equal(RuntimeMode.Kubernetes,
            (await ApiAssert.Success<NavigationSettingsResponse>(await PutAsync(ws, RuntimeMode.Kubernetes, client: admin))).RuntimeMode);
    }

    [Fact]
    public async Task Audit_RecordsChangedFieldsOnly()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SaveAsync(ws, RuntimeMode.Docker); // the default: no change
        await SaveAsync(ws, RuntimeMode.Kubernetes);
        await SaveAsync(ws, RuntimeMode.Kubernetes); // same again

        using var scope = api.Services.CreateScope();
        var events = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.WorkspaceId == ws.Id && e.Category == AuditCategory.Settings).ToListAsync(Ct);
        var only = Assert.Single(events);
        Assert.Equal(AuditActions.SettingsUpdate, only.Action);
        Assert.Equal(SettingSections.Navigation.Key, only.TargetKey);
        Assert.Contains("\"fields\":[\"runtimeMode\"]", only.Details);
        Assert.DoesNotContain("kubernetes", only.Details); // names, never values
    }

    [Fact]
    public async Task Get_InvalidStoredValue_FallsBackToDefaults()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        using (var scope = api.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<ISettingRepository>();
            await settings.AddAsync(new Setting(ws.Id, SettingSections.Navigation.Key, "{\"runtimeMode\":\"swarm\"}", "tester", DateTime.UtcNow), Ct);
            await settings.SaveChangesAsync(Ct);
        }

        Assert.Equal(RuntimeMode.Docker, (await GetAsync(ws)).RuntimeMode);
    }

    [Fact]
    public async Task Get_StoredValueMissingAField_TakesTheDefault()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        using (var scope = api.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<ISettingRepository>();
            await settings.AddAsync(new Setting(ws.Id, SettingSections.Navigation.Key, "{\"later\":1}", "tester", DateTime.UtcNow), Ct);
            await settings.SaveChangesAsync(Ct);
        }

        Assert.Equal(RuntimeMode.Docker, (await GetAsync(ws)).RuntimeMode);
    }

    [Fact]
    public async Task InstallationRows_AreOnePerKey()
    {
        using var scope = api.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISettingRepository>();
        var key = $"test_{Guid.NewGuid():N}";
        await settings.AddAsync(new Setting(null, key, "{}", "tester", DateTime.UtcNow), Ct);
        Assert.True(await settings.TrySaveAsync(Ct));

        await settings.AddAsync(new Setting(null, key, "{}", "tester", DateTime.UtcNow), Ct);
        Assert.False(await settings.TrySaveAsync(Ct));
        Assert.NotNull(await settings.FindAsync(null, key, Ct));
    }
}
