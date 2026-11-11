using FluentResults;
using TimeOps.Contracts.Secrets;

namespace TimeOps.Application.Features.Secrets;

/// <summary>Workspace secrets: create, list (never values), set a new value, delete when unused.</summary>
public interface ISecretService
{
    Task<Result<IReadOnlyList<WorkspaceSecretResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<WorkspaceSecretResponse>> CreateAsync(Guid workspaceId, CreateSecretRequest request, string actor, CancellationToken ct);

    Task<Result<WorkspaceSecretResponse>> UpdateAsync(Guid workspaceId, Guid secretId, UpdateSecretRequest request, string actor, CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid secretId, CancellationToken ct);

    /// <summary>
    /// Queues a re-apply of each application (its last successful apply snapshot, with current secret values) and starts
    /// what can start now: one application per cluster at a time (<see cref="ISecretApplySequencer"/>).
    /// </summary>
    Task<Result<IReadOnlyList<SecretApplyResultResponse>>> ApplyAsync(Guid workspaceId, Guid secretId, ApplySecretRequest request, string actor,
        CancellationToken ct);
}
