using FluentResults;
using TimeOps.Contracts.SecretGroups;

namespace TimeOps.Application.Features.SecretGroups;

/// <summary>Secret groups: list, create, change description and scopes, delete when empty and unused. Changes are audited.</summary>
public interface ISecretGroupService
{
    Task<Result<IReadOnlyList<SecretGroupResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<SecretGroupResponse>> CreateAsync(Guid workspaceId, CreateSecretGroupRequest request, string actor, CancellationToken ct);

    Task<Result<SecretGroupResponse>> UpdateAsync(Guid workspaceId, Guid groupId, UpdateSecretGroupRequest request, string actor, CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid groupId, CancellationToken ct);
}
