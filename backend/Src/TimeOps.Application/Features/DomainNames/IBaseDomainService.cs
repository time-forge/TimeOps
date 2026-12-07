using FluentResults;
using TimeOps.Contracts.DomainNames;

namespace TimeOps.Application.Features.DomainNames;

/// <summary>
/// Base domains (spec 2026-12-07-base-domains-design): a wildcard record pointing at a Docker host's proxy, offered as a
/// suffix when adding a domain and used by "Generate domain". Saving checks the wildcard (a warning, never a refusal).
/// </summary>
public interface IBaseDomainService
{
    /// <summary>Every base domain of the workspace, or one Docker host's.</summary>
    Task<Result<BaseDomainListResponse>> ListAsync(Guid workspaceId, Guid? dockerHostId, CancellationToken ct);

    Task<Result<BaseDomainResponse>> CreateAsync(Guid workspaceId, CreateBaseDomainRequest request, string actor, CancellationToken ct);

    /// <summary>Makes it the default of its target (the previous default is cleared), or clears it.</summary>
    Task<Result<BaseDomainResponse>> UpdateAsync(Guid workspaceId, Guid id, UpdateBaseDomainRequest request, string actor, CancellationToken ct);

    /// <summary>Application domains made from it stay (they are plain hostnames).</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid id, string actor, CancellationToken ct);

    /// <summary>Checks the wildcard record again.</summary>
    Task<Result<BaseDomainResponse>> CheckAsync(Guid workspaceId, Guid id, CancellationToken ct);
}
