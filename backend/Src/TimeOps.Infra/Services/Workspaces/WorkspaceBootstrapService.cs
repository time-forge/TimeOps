using TimeOps.Domains.Repositories;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Workspaces;

public sealed class WorkspaceBootstrapService(IWorkspaceRepository workspaces, IWorkspaceSlugService slugs)
    : IWorkspaceBootstrapService
{
    public async Task EnsureDefaultWorkspaceAsync(CancellationToken ct)
    {
        if (await workspaces.AnyAsync(ct)) return;

        var slug = await slugs.GenerateUniqueAsync(Workspace.DefaultName, ct);
        await workspaces.AddAsync(new Workspace(Workspace.DefaultName, slug, description: null), ct);
        await workspaces.SaveChangesAsync(ct);
    }
}
