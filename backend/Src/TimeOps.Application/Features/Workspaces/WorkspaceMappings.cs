using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Workspaces;

public static class WorkspaceMappings
{
    public static WorkspaceResponse ToResponse(this Workspace workspace, string? role) =>
        new(workspace.Id, workspace.Name, workspace.Slug, workspace.Description, workspace.CreatedAt, workspace.UpdatedAt, role);
}
