using FluentResults;
using TimeOps.Contracts.Environments;

namespace TimeOps.Application.Features.Environments;

/// <summary>Environments of a workspace (stages applications are labelled with), their order and placement rules. Changes are audited.</summary>
public interface IEnvironmentService
{
    Task<Result<IReadOnlyList<EnvironmentResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<EnvironmentResponse>> GetAsync(Guid workspaceId, Guid environmentId, CancellationToken ct);

    Task<Result<EnvironmentResponse>> CreateAsync(Guid workspaceId, CreateEnvironmentRequest request, string actor, CancellationToken ct);

    Task<Result<EnvironmentResponse>> UpdateAsync(Guid workspaceId, Guid environmentId, UpdateEnvironmentRequest request, string actor,
        CancellationToken ct);

    Task<Result<IReadOnlyList<EnvironmentResponse>>> ReorderAsync(Guid workspaceId, ReorderEnvironmentsRequest request, CancellationToken ct);

    /// <summary>Its applications keep running, unlabelled; refused while a variable group scope names it.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid environmentId, CancellationToken ct);

    /// <summary>What the rules say about a place: the default to pre-fill and the allowed set (empty = any).</summary>
    Task<Result<EnvironmentMatchResponse>> MatchAsync(Guid workspaceId, Guid clusterId, string @namespace, CancellationToken ct);

    /// <summary>The same for a Docker host (Docker application form).</summary>
    Task<Result<EnvironmentMatchResponse>> MatchDockerHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);
}
