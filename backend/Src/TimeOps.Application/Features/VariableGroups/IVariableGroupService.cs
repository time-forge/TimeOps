using FluentResults;
using TimeOps.Contracts.VariableGroups;

namespace TimeOps.Application.Features.VariableGroups;

/// <summary>Variable groups: list, create, change description and scopes, delete when empty and unused. Changes are audited.</summary>
public interface IVariableGroupService
{
    Task<Result<IReadOnlyList<VariableGroupResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<VariableGroupResponse>> CreateAsync(Guid workspaceId, CreateVariableGroupRequest request, string actor, CancellationToken ct);

    Task<Result<VariableGroupResponse>> UpdateAsync(Guid workspaceId, Guid groupId, UpdateVariableGroupRequest request, string actor, CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken ct);
}
