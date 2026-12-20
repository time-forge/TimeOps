using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.VariableGroups;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.VariableTest;

internal static class VariableRequests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string Url(TestWorkspace ws, string suffix = "") => ws.Url(VariableEndpoints.Group + suffix);

    public static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, string name, string value, Guid? groupId = null, string? description = null) =>
        ws.Client.PostAsJsonAsync(Url(ws), new CreateVariableRequest(name, value, description, groupId), TestJson.Options, Ct);

    public static async Task<WorkspaceVariableResponse> CreateAsync(TestWorkspace ws, string name, string value, Guid? groupId = null) =>
        await ApiAssert.Success<WorkspaceVariableResponse>(await PostAsync(ws, name, value, groupId));

    public static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, Guid id, string? value, string? description = null) =>
        ws.Client.PutAsJsonAsync(Url(ws, $"/{id}"), new UpdateVariableRequest(value, description), TestJson.Options, Ct);

    public static Task<HttpResponseMessage> DeleteAsync(TestWorkspace ws, Guid id) => ws.Client.DeleteAsync(Url(ws, $"/{id}"), Ct);

    public static async Task<List<WorkspaceVariableResponse>> ListAsync(TestWorkspace ws) =>
        await ApiAssert.Success<List<WorkspaceVariableResponse>>(await ws.Client.GetAsync(Url(ws), Ct));

    public static async Task<VariableGroupResponse> GroupAsync(TestWorkspace ws, string name) =>
        await ApiAssert.Success<VariableGroupResponse>(await ws.Client.PostAsJsonAsync(ws.Url(VariableGroupEndpoints.Group),
            new CreateVariableGroupRequest(name, null, []), TestJson.Options, Ct));
}

public sealed class VariableTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Url = "https://api.example.com";

    /// <summary>A Kubernetes application that references <paramref name="names"/> with these groups attached (seeded directly).</summary>
    private async Task SeedAppAsync(TestWorkspace ws, string name, Guid[] groups, params string[] names)
    {
        var cluster = await ClusterRequests.CreateAsync(ws, "c-" + Guid.NewGuid().ToString("N")[..8]);
        using var scope = api.Services.CreateScope();
        var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
        var app = new App(ws.Id, cluster.Id, name, "apps", AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", null, null,
            false, false, App.DefaultTimeoutSeconds, "tester", DateTime.UtcNow);
        app.SetVariableRefs(names);
        app.SetVariableGroups(groups);
        await apps.AddAsync(app, Ct);
        await apps.SaveChangesAsync(Ct);
    }

    private async Task SeedDockerAppAsync(TestWorkspace ws, string name, params string[] names)
    {
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost()));
        using var scope = api.Services.CreateScope();
        var hosts = scope.ServiceProvider.GetRequiredService<IDockerHostRepository>();
        var host = new DockerHost(ws.Id, "docker", server.Id, "tester", DateTime.UtcNow);
        await hosts.AddAsync(host, Ct);
        await hosts.SaveChangesAsync(Ct);
        var apps = scope.ServiceProvider.GetRequiredService<IDockerAppRepository>();
        var app = new DockerApp(ws.Id, host.Id, name, "dp1:x", DockerApp.DefaultTimeoutSeconds, "tester", DateTime.UtcNow);
        app.SetVariableRefs(names);
        await apps.AddAsync(app, Ct);
        await apps.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Create_NormalizesName_ReturnsValueAsGiven()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var created = await VariableRequests.CreateAsync(ws, " api-url ", " {\"a\": 'ẩ'}\n\t ");
        var listed = Assert.Single(await VariableRequests.ListAsync(ws));

        Assert.Equal(("API_URL", " {\"a\": 'ẩ'}\n\t ", ws.Id, VariableGroup.DefaultName), (created.Name, created.Value, created.GroupId, created.GroupName));
        Assert.Equal((created.Id, created.Value), (listed.Id, listed.Value));
        Assert.Empty(listed.UsedBy);
    }

    public static TheoryData<string> BadValues =>
    [
        "", new string('a', WorkspaceVariable.ValueMaxBytes + 1), "a\rb", "a\0b", "x ${{ secrets.DB }}", "${{ vars.X }}", "${{",
    ];

    [Theory]
    [MemberData(nameof(BadValues))]
    public async Task BadValue_IsBadRequest_OnCreateAndUpdate(string value)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var good = await VariableRequests.CreateAsync(ws, "GOOD", Url);

        await ApiAssert.Error(await VariableRequests.PostAsync(ws, "BAD", value), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await VariableRequests.PutAsync(ws, good.Id, value), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        Assert.Equal(Url, Assert.Single(await VariableRequests.ListAsync(ws)).Value);
    }

    [Fact]
    public async Task Create_BadName_IsBadRequest()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await VariableRequests.PostAsync(ws, "1KEY", Url), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task SameName_OncePerGroup_AndNextToASecret()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var prod = await VariableRequests.GroupAsync(ws, "prod");
        await SecretRequests.CreateAsync(ws, "API_URL");
        await VariableRequests.CreateAsync(ws, "API_URL", Url);

        var inProd = await VariableRequests.CreateAsync(ws, "API_URL", Url, prod.Id);

        Assert.Equal((prod.Id, "prod"), (inProd.GroupId, inProd.GroupName));
        await ApiAssert.Error(await VariableRequests.PostAsync(ws, "api-url", Url), HttpStatusCode.Conflict, VariableErrors.Codes.NameTaken);
        await ApiAssert.Error(await VariableRequests.PostAsync(ws, "OTHER", Url, Guid.NewGuid()), HttpStatusCode.NotFound,
            VariableGroupErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Update_NullValue_KeepsValue_ReplacesDescription()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await ApiAssert.Success<WorkspaceVariableResponse>(await VariableRequests.PostAsync(ws, "API_URL", Url, description: "the api"));

        var cleared = await ApiAssert.Success<WorkspaceVariableResponse>(await VariableRequests.PutAsync(ws, created.Id, null));
        var changed = await ApiAssert.Success<WorkspaceVariableResponse>(await VariableRequests.PutAsync(ws, created.Id, "new", "again"));

        Assert.Equal("the api", created.Description);
        Assert.Equal((Url, null), (cleared.Value, cleared.Description));
        Assert.Equal(("new", "again"), (changed.Value, changed.Description));
    }

    [Fact]
    public async Task Delete_InUse_IsConflict_NamesKubernetesAndDockerApps()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        await SeedAppAsync(ws, "web", [ws.Id], "API_URL");
        await SeedDockerAppAsync(ws, "shop", "API_URL");

        var usedBy = Assert.Single(await VariableRequests.ListAsync(ws)).UsedBy;
        var error = await ApiAssert.Error(await VariableRequests.DeleteAsync(ws, variable.Id), HttpStatusCode.Conflict, VariableErrors.Codes.InUse);

        Assert.Equal([("web", VariableUsageRuntime.Cluster), ("shop", VariableUsageRuntime.Docker)], usedBy.Select(u => (u.AppName, u.Runtime)));
        Assert.StartsWith("c-", usedBy[0].Location, StringComparison.Ordinal);
        Assert.Equal("docker", usedBy[1].Location);
        Assert.All(usedBy, u => Assert.Null(u.AppliedValue));
        Assert.Contains("web", error.Message, StringComparison.Ordinal);
        Assert.Contains("shop", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A later attached group holds the name: the first variable is not what the application gets.</summary>
    [Fact]
    public async Task Delete_ShadowedByLaterGroup_IsAllowed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var prod = await VariableRequests.GroupAsync(ws, "prod");
        var shadowed = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var used = await VariableRequests.CreateAsync(ws, "API_URL", Url, prod.Id);
        await SeedAppAsync(ws, "web", [ws.Id, prod.Id], "API_URL");

        await ApiAssert.Error(await VariableRequests.DeleteAsync(ws, used.Id), HttpStatusCode.Conflict, VariableErrors.Codes.InUse);
        Assert.Equal(HttpStatusCode.NoContent, (await VariableRequests.DeleteAsync(ws, shadowed.Id)).StatusCode);
    }

    [Fact]
    public async Task GroupHoldingOnlyAVariable_IsCounted_AndCannotBeDeleted()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var prod = await VariableRequests.GroupAsync(ws, "prod");
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url, prod.Id);

        var groups = await ApiAssert.Success<List<VariableGroupResponse>>(await ws.Client.GetAsync(ws.Url(VariableGroupEndpoints.Group), Ct));
        Assert.Equal((0, 1), groups.Where(g => g.Id == prod.Id).Select(g => (g.SecretCount, g.VariableCount)).Single());
        await ApiAssert.Error(await ws.Client.DeleteAsync(ws.Url($"{VariableGroupEndpoints.Group}/{prod.Id}"), Ct), HttpStatusCode.Conflict,
            VariableGroupErrors.Codes.NotEmpty);

        await VariableRequests.DeleteAsync(ws, variable.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ws.Url($"{VariableGroupEndpoints.Group}/{prod.Id}"), Ct)).StatusCode);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherWorkspacesVariable_IsNotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var group = await VariableRequests.GroupAsync(ws, "prod");

        await ApiAssert.Error(await VariableRequests.PutAsync(other, variable.Id, "x"), HttpStatusCode.NotFound, VariableErrors.Codes.NotFound);
        await ApiAssert.Error(await VariableRequests.DeleteAsync(other, variable.Id), HttpStatusCode.NotFound, VariableErrors.Codes.NotFound);
        await ApiAssert.Error(await VariableRequests.PostAsync(other, "API_URL", Url, group.Id), HttpStatusCode.NotFound, VariableGroupErrors.Codes.NotFound);
        Assert.Empty(await VariableRequests.ListAsync(other));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Member_ReadsValues_NeedsVariablesEditToWrite()
    {
        await using var own = new ClusterApiFactory(); // grants are installation-wide
        var ws = await TestWorkspace.CreateAsync(own);
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", Url);
        var member = ws.As((await TestMember.CreateAsync(own, ws, WorkspaceRoles.User)).Client);
        await Grants.AddAsync(own, Permissions.Secrets.Edit); // not enough

        Assert.Equal(Url, Assert.Single(await VariableRequests.ListAsync(member)).Value);
        foreach (var response in new[]
                 {
                     await VariableRequests.PostAsync(member, "X", "x"), await VariableRequests.PutAsync(member, variable.Id, "x"),
                     await VariableRequests.DeleteAsync(member, variable.Id),
                 })
        {
            var error = await ApiAssert.Error(response, HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
            Assert.Contains(Permissions.Variables.Edit, error.Message, StringComparison.Ordinal);
        }

        await Grants.AddAsync(own, Permissions.Variables.Edit);
        await VariableRequests.CreateAsync(member, "X", "x");
    }

    [Fact]
    public async Task Audit_RecordsNameAndChange_NeverTheValue()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var variable = await VariableRequests.CreateAsync(ws, "API_URL", "audit-marker-1");
        await VariableRequests.PutAsync(ws, variable.Id, "audit-marker-2");
        await VariableRequests.PutAsync(ws, variable.Id, "audit-marker-2", "described");
        await VariableRequests.DeleteAsync(ws, variable.Id);

        using var scope = api.Services.CreateScope();
        var events = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.WorkspaceId == ws.Id && e.TargetKey == variable.Id.ToString()).OrderBy(e => e.Id).ToListAsync(Ct);

        Assert.Equal([AuditActions.VariableCreate, AuditActions.VariableUpdate, AuditActions.VariableUpdate, AuditActions.VariableDelete],
            events.Select(e => e.Action));
        Assert.All(events, e => Assert.Equal((AuditCategory.WorkspaceSecret, "API_URL"), (e.Category, e.TargetName)));
        Assert.Contains("\"value_changed\":true", events[1].Details, StringComparison.Ordinal);
        Assert.Contains("\"value_changed\":false", events[2].Details, StringComparison.Ordinal);
        Assert.All(events, e => Assert.DoesNotContain("audit-marker", e.Details ?? "", StringComparison.Ordinal));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task List_NeverContainsASecretValue()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        await SecretRequests.CreateAsync(ws, "API_URL", "s3cret-marker");
        await VariableRequests.CreateAsync(ws, "API_URL", Url);

        Assert.DoesNotContain("s3cret-marker", await ws.Client.GetStringAsync(VariableRequests.Url(ws), Ct), StringComparison.Ordinal);
    }
}
