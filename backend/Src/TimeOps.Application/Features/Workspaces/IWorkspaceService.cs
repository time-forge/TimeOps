using FluentResults;
using TimeOps.Contracts.Workspaces;

namespace TimeOps.Application.Features.Workspaces;

/// <summary>Workspace use cases. Each method is one use case; errors come from <see cref="WorkspaceErrors"/>.</summary>
public interface IWorkspaceService
{
    Task<Result<IReadOnlyList<WorkspaceResponse>>> ListAsync(CancellationToken ct);

    Task<Result<WorkspaceResponse>> GetAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>Slug is optional: when empty, a unique slug is generated from the name.</summary>
    Task<Result<WorkspaceResponse>> CreateAsync(CreateWorkspaceRequest request, CancellationToken ct);

    Task<Result<WorkspaceResponse>> UpdateAsync(Guid workspaceId, UpdateWorkspaceRequest request, CancellationToken ct);

    /// <summary>Refuses to delete the last workspace (409 WORKSPACE_LAST).</summary>
    Task<Result> DeleteAsync(Guid workspaceId, CancellationToken ct);
}
