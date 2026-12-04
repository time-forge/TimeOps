using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Abstractions;

/// <summary>Wakes the run worker. The table stays the source of truth; the queue only carries run ids.</summary>
public interface IRunQueue
{
    void Enqueue(Guid runId);

    IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct);
}

/// <summary>Live run events for viewers (SignalR in the Api; nothing in the CLI).</summary>
public interface IRunEvents
{
    Task LineAsync(Guid runId, RunLogLine line);

    Task StepAsync(Guid runId, RunStepResponse step);

    Task StatusAsync(Guid runId, RunResponse run);

    /// <summary>Status of an application run (lines and steps use <see cref="LineAsync"/> / <see cref="StepAsync"/>).</summary>
    Task AppStatusAsync(Guid runId, AppRunResponse run);

    /// <summary>Status of a Docker application run (lines and steps use <see cref="LineAsync"/> / <see cref="StepAsync"/>).</summary>
    Task DockerAppStatusAsync(Guid runId, DockerAppRunResponse run);
}

/// <summary>Wakes the application run worker (same rules as <see cref="IRunQueue"/>).</summary>
public interface IAppRunQueue
{
    void Enqueue(Guid runId);

    IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct);
}

/// <summary>Wakes the Docker application run worker (same rules as <see cref="IRunQueue"/>).</summary>
public interface IDockerAppRunQueue
{
    void Enqueue(Guid runId);

    IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct);
}

/// <summary>Log lines not yet flushed to the database, so a viewer joining mid-run misses none.</summary>
public interface IRunLogBuffer
{
    void Append(Guid runId, RunLogLine line);

    /// <summary>Buffered lines with a sequence greater than <paramref name="afterSeq"/>, in order.</summary>
    IReadOnlyList<RunLogLine> After(Guid runId, long afterSeq);

    /// <summary>Drops lines up to <paramref name="seq"/> (they are in the database now).</summary>
    void Flushed(Guid runId, long seq);

    void Clear(Guid runId);
}

/// <summary>Cancellation of runs executing in this process.</summary>
public interface IRunCancellation
{
    CancellationTokenSource Register(Guid runId, CancellationToken stopping);

    /// <summary>False when the run is not executing in this process.</summary>
    bool Cancel(Guid runId);

    /// <summary>True when <see cref="Cancel"/> stopped it (not a process shutdown).</summary>
    bool WasCancelledByUser(Guid runId);

    void Unregister(Guid runId);
}
