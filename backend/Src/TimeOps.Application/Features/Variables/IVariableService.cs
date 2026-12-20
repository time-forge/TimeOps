using FluentResults;
using TimeOps.Contracts.Secrets;
using TimeOps.Contracts.Variables;

namespace TimeOps.Application.Features.Variables;

/// <summary>Workspace variables (configuration that is not secret): create, list with values, change, delete when unused.</summary>
public interface IVariableService
{
    Task<Result<IReadOnlyList<WorkspaceVariableResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<WorkspaceVariableResponse>> CreateAsync(Guid workspaceId, CreateVariableRequest request, string actor, CancellationToken ct);

    Task<Result<WorkspaceVariableResponse>> UpdateAsync(Guid workspaceId, Guid variableId, UpdateVariableRequest request, string actor,
        CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid variableId, CancellationToken ct);

    /// <summary>
    /// As <c>ISecretService.ApplyAsync</c>, in the same queue: re-applies each Kubernetes application with the current values,
    /// one application per cluster at a time. Docker applications are applied from their own page.
    /// </summary>
    Task<Result<IReadOnlyList<SecretApplyResultResponse>>> ApplyAsync(Guid workspaceId, Guid variableId, ApplyVariableRequest request, string actor,
        CancellationToken ct);
}
