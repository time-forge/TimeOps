using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

public interface IPipelineRepository : IRepository<Pipeline>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<Pipeline?> FindAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct);

    /// <summary>Ordered by name.</summary>
    Task<IReadOnlyList<Pipeline>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptPipelineId, CancellationToken ct);

    /// <summary>False when the name was taken meanwhile (unique index).</summary>
    Task<bool> TrySaveChangesAsync(CancellationToken ct);

    /// <summary>Deletes the pipeline with its runs, unless one is queued or running (one statement); false when nothing was deleted.</summary>
    Task<bool> TryDeleteAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct);
}
