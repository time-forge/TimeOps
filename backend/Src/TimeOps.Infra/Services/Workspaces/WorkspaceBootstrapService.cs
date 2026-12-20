using TimeOps.Domains.Repositories;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Workspaces;

public sealed class WorkspaceBootstrapService(IWorkspaceRepository workspaces, IVariableGroupRepository variableGroups, IWorkspaceSlugService slugs)
    : IWorkspaceBootstrapService
{
    public async Task EnsureDefaultWorkspaceAsync(CancellationToken ct)
    {
        if (await workspaces.AnyAsync(ct)) return;

        var slug = await slugs.GenerateUniqueAsync(Workspace.DefaultName, ct);
        var workspace = new Workspace(Workspace.DefaultName, slug, description: null);
        await workspaces.AddAsync(workspace, ct);
        await variableGroups.AddAsync(VariableGroup.CreateDefault(workspace.Id, workspace.CreatedBy, workspace.CreatedAt), ct);
        await workspaces.SaveChangesAsync(ct);
    }
}
