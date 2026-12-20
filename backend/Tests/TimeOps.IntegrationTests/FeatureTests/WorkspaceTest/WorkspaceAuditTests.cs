using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.WorkspaceTest;

/// <summary>
/// Creating, renaming and deleting a workspace is audited: create and update in the workspace's own trail (its Audit log
/// page), delete at installation level, because the workspace's trail can no longer be opened.
/// </summary>
public sealed class WorkspaceAuditTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string Route = TestWorkspace.Route;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<List<AuditEvent>> AuditOfAsync(Guid workspaceId)
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<AuditEvent>().AsNoTracking()
            .Where(e => e.TargetType == WorkspaceAudit.TargetType && e.TargetKey == workspaceId.ToString())
            .OrderBy(e => e.Id).ToListAsync(Ct);
    }

    private static JsonElement Details(AuditEvent e) => JsonDocument.Parse(e.Details!).RootElement;

    private async Task<(HttpClient Client, WorkspaceResponse Workspace)> CreateAsync(string name = "Audit Team")
    {
        var client = await api.CreateSignedInClientAsync();
        var created = await ApiAssert.Success<WorkspaceResponse>(
            await client.PostAsJsonAsync(Route, new CreateWorkspaceRequest(name, null, "first"), Ct));
        return (client, created);
    }

    [Fact]
    public async Task Create_IsAudited_InTheNewWorkspacesTrail()
    {
        var (_, created) = await CreateAsync();

        var e = Assert.Single(await AuditOfAsync(created.Id));
        Assert.Equal(AuditActions.WorkspaceCreate, e.Action);
        Assert.Equal(AuditCategory.Workspace, e.Category);
        Assert.Equal(AuditOutcome.Succeeded, e.Outcome);
        Assert.Equal(created.Id, e.WorkspaceId);
        Assert.Equal(created.Name, e.TargetName);
        Assert.Equal(TimeOpsApiFactory.AdminEmail, e.ActorName);
        Assert.Equal(created.Slug, Details(e).GetProperty(WorkspaceAudit.Details.Slug).GetString());
    }

    [Fact]
    public async Task Update_IsAudited_WithTheChangedFieldsAndThePreviousNameAndSlug()
    {
        var (client, created) = await CreateAsync();
        var slug = $"audit-{Guid.NewGuid():N}"[..20];

        await ApiAssert.Success<WorkspaceResponse>(await client.PutAsJsonAsync(
            $"{Route}/{created.Id}", new UpdateWorkspaceRequest("Audit Renamed", slug, "second"), Ct));

        var e = (await AuditOfAsync(created.Id)).Last();
        Assert.Equal(AuditActions.WorkspaceUpdate, e.Action);
        Assert.Equal(created.Id, e.WorkspaceId);
        Assert.Equal("Audit Renamed", e.TargetName);
        var details = Details(e);
        Assert.Equal(["name", "slug", "description"],
            details.GetProperty(WorkspaceAudit.Details.Changed).EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(created.Name, details.GetProperty(WorkspaceAudit.Details.PreviousName).GetString());
        Assert.Equal(created.Slug, details.GetProperty(WorkspaceAudit.Details.PreviousSlug).GetString());
        Assert.Equal(slug, details.GetProperty(WorkspaceAudit.Details.Slug).GetString());
        // The description is named as changed, never copied into the trail.
        Assert.DoesNotContain("second", e.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_WithoutAChange_IsNotAudited()
    {
        var (client, created) = await CreateAsync();

        await ApiAssert.Success<WorkspaceResponse>(await client.PutAsJsonAsync(
            $"{Route}/{created.Id}", new UpdateWorkspaceRequest(created.Name, created.Slug, created.Description), Ct));

        Assert.Equal([AuditActions.WorkspaceCreate], (await AuditOfAsync(created.Id)).Select(e => e.Action));
    }

    [Fact]
    public async Task Delete_IsAudited_AtInstallationLevel()
    {
        var (client, created) = await CreateAsync("Audit Gone");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Route}/{created.Id}", Ct)).StatusCode);

        var e = (await AuditOfAsync(created.Id)).Last();
        Assert.Equal(AuditActions.WorkspaceDelete, e.Action);
        Assert.Equal(AuditCategory.Workspace, e.Category);
        Assert.Null(e.WorkspaceId);
        Assert.Equal("Audit Gone", e.TargetName);
        Assert.Equal(TimeOpsApiFactory.AdminEmail, e.ActorName);
        Assert.Equal(created.Slug, Details(e).GetProperty(WorkspaceAudit.Details.Slug).GetString());
    }

    [Fact]
    public async Task RefusedChanges_AreNotAudited()
    {
        var client = await api.CreateSignedInClientAsync();
        var defaultWs = Assert.Single(await ApiAssert.Success<List<WorkspaceResponse>>(await client.GetAsync(Route, Ct)),
            w => w.Slug == Workspace.DefaultSlug);
        // Another workspace exists in this shared database (the class creates some), so only the default rule refuses.
        await CreateAsync("Audit Keep");

        await ApiAssert.Error(await client.DeleteAsync($"{Route}/{defaultWs.Id}", Ct),
            HttpStatusCode.Conflict, WorkspaceErrors.Codes.DefaultWorkspace);
        await ApiAssert.Error(await client.PutAsJsonAsync($"{Route}/{defaultWs.Id}",
            new UpdateWorkspaceRequest(defaultWs.Name, "not-default", null), Ct), HttpStatusCode.Conflict, WorkspaceErrors.Codes.DefaultWorkspaceSlug);

        Assert.Empty(await AuditOfAsync(defaultWs.Id));
    }
}
