using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Pipeline runs and their steps (children of the run).</summary>
public interface IPipelineRunRepository : IRepository<PipelineRun>
{
    /// <summary>
    /// Saves the run, its steps and the pipeline's new run number at once. False when another run of the pipeline is active or
    /// took the number (unique indexes), or the pipeline is gone: nothing is saved and nothing stays tracked.
    /// </summary>
    Task<bool> TryAddAsync(PipelineRun run, IReadOnlyList<PipelineRunStep> steps, CancellationToken ct);

    /// <summary>Untracked (the worker changes the row while others read it); null when missing or in another workspace.</summary>
    Task<PipelineRun?> FindAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>The steps of a run in order, untracked.</summary>
    Task<IReadOnlyList<PipelineRunStep>> ListStepsAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Runs of one pipeline, newest first.</summary>
    Task<(IReadOnlyList<PipelineRun> Items, int Total)> ListAsync(Guid workspaceId, Guid pipelineId, int skip, int take, CancellationToken ct);

    /// <summary>The newest run of each pipeline that has one.</summary>
    Task<IReadOnlyList<PipelineRun>> ListLastAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The queued or running run of a pipeline, if any (untracked).</summary>
    Task<PipelineRun?> FindActiveAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct);

    /// <summary>A queued run becomes cancelled (compare-and-swap); false when it is no longer queued.</summary>
    Task<bool> TryCancelQueuedAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct);

    // Worker methods (no workspace id: by run id after a claim, or across workspaces returning ids only).

    Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(CancellationToken ct);

    /// <summary>Running runs whose lease expired become interrupted. Returns how many.</summary>
    Task<int> InterruptExpiredAsync(DateTime now, CancellationToken ct);

    Task<bool> TryClaimAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct);

    Task<bool> RenewLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct);

    /// <summary>The run and its steps in order, tracked, by id only (after a claim).</summary>
    Task<(PipelineRun Run, IReadOnlyList<PipelineRunStep> Steps)?> FindForExecutionAsync(Guid runId, CancellationToken ct);
}
