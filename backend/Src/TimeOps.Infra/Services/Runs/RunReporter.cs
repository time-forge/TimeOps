using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Runs;
using RunStatus = TimeOps.Domains.Entities.RunStatus;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Engine;
using TimeOps.Provisioning.Profiles;

namespace TimeOps.Infra.Services.Runs;

/// <summary>
/// Turns engine events into run state: numbers each (already masked) line, pushes it live in order, and stores lines
/// in chunks (flush interval, chunk size, step end): one DB write per state change, not per line.
/// Every database operation goes through one lock (the scoped DbContext is not thread-safe); live events go through
/// one ordered queue, so viewers receive lines in sequence order.
/// </summary>
internal sealed class RunReporter : IProvisionReporter, IAsyncDisposable
{
    private readonly ProvisionRun _run;
    private readonly IRunRepository _runs;
    private readonly IRunEvents _events;
    private readonly ProvisioningOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private readonly SemaphoreSlim _db = new(1, 1);
    private readonly object _lines = new();
    private readonly RunLogChunker _log;
    private readonly Dictionary<int, ProvisionRunStep> _steps = [];
    private readonly Channel<Func<Task>> _live = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _sender;
    private Task? _flusher;
    private Guid? _currentStep;
    private ProvisionRunStep? _openStep;

    public RunReporter(ProvisionRun run, IRunRepository runs, IRunEvents events, IRunLogBuffer buffer, ProvisioningOptions options,
        TimeProvider time, ILogger logger)
    {
        (_run, _runs, _events, _options, _time, _logger) = (run, runs, events, options, time, logger);
        _log = new RunLogChunker(run.Id, run.LastSeq, run.LogBytes, run.LogTruncated, buffer, options);
        _sender = SendLiveAsync();
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public void Start() => _flusher = FlushLoopAsync();

    public async Task StepStartedAsync(int index, ProfileStep step, CancellationToken ct)
    {
        var entity = new ProvisionRunStep(_run.WorkspaceId, _run.Id, index + 1, step.Key, step.Name, Now);
        await WithDbAsync(async () =>
        {
            await FlushLockedAsync(ct);
            await _runs.AddStepAsync(entity, ct);
            await _runs.SaveChangesAsync(ct);
        });
        lock (_lines)
        {
            _steps[index] = entity;
            _currentStep = entity.Id;
            _openStep = entity;
        }
        // Snapshot now: the entity changes when the step finishes, maybe before the sender reaches this event.
        var started = entity.ToResponse();
        Publish(() => _events.StepAsync(_run.Id, started));
    }

    public void Line(int index, string text, bool isError)
    {
        lock (_lines)
        {
            if (_log.Append(_currentStep, text) is not { } line) return;
            Publish(() => _events.LineAsync(_run.Id, line)); // queued in sequence order (we hold the lock)
        }
    }

    public async Task StepFinishedAsync(int index, ProfileStep step, StepResult result, CancellationToken ct)
    {
        var entity = _steps[index];
        await CloseStepAsync(entity, result.Status switch
        {
            StepStatus.Ok => StepStatuses.Ok,
            StepStatus.Changed => StepStatuses.Changed,
            StepStatus.Failed => StepStatuses.Failed,
            _ => StepStatuses.Skipped,
        }, result.Message, (int)result.Duration.TotalMilliseconds, ct);
    }

    /// <summary>Closes the step that was executing when the run was cancelled, interrupted or failed unexpectedly.</summary>
    public async Task CloseOpenStepAsync(string message)
    {
        ProvisionRunStep? open;
        lock (_lines) open = _openStep;
        if (open is null) return;
        await CloseStepAsync(open, StepStatuses.Failed, message, (int)(Now - open.StartedAt).TotalMilliseconds, CancellationToken.None);
    }

    /// <summary>Stores what is left, then the run's final state (after the flusher stopped).</summary>
    public async Task FinishAsync(RunStatus status, string? error)
    {
        await StopFlusherAsync();
        await WithDbAsync(async () =>
        {
            await FlushLockedAsync(CancellationToken.None);
            _run.Finish(status, error, Now);
            await _runs.SaveChangesAsync(CancellationToken.None);
        });
        var finished = _run.ToResponse();
        Publish(() => _events.StatusAsync(_run.Id, finished));
    }

    private async Task CloseStepAsync(ProvisionRunStep entity, string status, string? message, int durationMs, CancellationToken ct)
    {
        await WithDbAsync(async () =>
        {
            await FlushLockedAsync(ct);
            entity.Finish(status, message, durationMs, Now);
            _run.CountStep(status);
            await _runs.SaveChangesAsync(ct);
        });
        lock (_lines)
        {
            if (_openStep == entity) _openStep = null;
        }
        var finished = entity.ToResponse();
        Publish(() => _events.StepAsync(_run.Id, finished));
    }

    /// <summary>Caller holds the DB lock: the snapshot and its write happen in order, so chunks and LastSeq never go back.</summary>
    private async Task FlushLockedAsync(CancellationToken ct)
    {
        (List<List<RunLogLine>> Chunks, long LastSeq, long Bytes, bool Truncated)? pending;
        lock (_lines) pending = _log.TakePending();
        if (pending is not { } taken) return;

        foreach (var chunk in taken.Chunks)
        {
            await _runs.AddLogAsync(new ProvisionRunLog(_run.WorkspaceId, _run.Id, chunk[0].StepId, chunk[0].Seq, chunk[^1].Seq,
                string.Join('\n', chunk.Select(l => l.Text)), Now), ct);
        }
        _run.RecordLog(taken.LastSeq, taken.Bytes, taken.Truncated);
        await _runs.SaveChangesAsync(ct);
        _log.Flushed(taken.LastSeq);
    }

    private async Task FlushLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_options.LogFlushMilliseconds));
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                try
                {
                    await WithDbAsync(() => FlushLockedAsync(_stop.Token));
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // Those lines stay in the live buffer; later lines keep being stored.
                    _logger.LogError(error, "Storing log lines of run {RunId} failed", _run.Id);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Queues a live event in order. Pass a snapshot taken by the caller, never a mutable entity read in the lambda.</summary>
    private void Publish(Func<Task> send) => _live.Writer.TryWrite(send);

    private async Task SendLiveAsync()
    {
        await foreach (var send in _live.Reader.ReadAllAsync())
        {
            try
            {
                await send();
            }
            catch (Exception error)
            {
                _logger.LogWarning(error, "Sending a live event of run {RunId} failed", _run.Id);
            }
        }
    }

    private async Task WithDbAsync(Func<Task> action)
    {
        await _db.WaitAsync();
        try
        {
            await action();
        }
        finally
        {
            _db.Release();
        }
    }

    private async Task StopFlusherAsync()
    {
        if (_stop.IsCancellationRequested) return;
        await _stop.CancelAsync();
        if (_flusher is not null) await _flusher;
    }

    public async ValueTask DisposeAsync()
    {
        await StopFlusherAsync();
        _live.Writer.TryComplete();
        await _sender;
        _stop.Dispose();
        _db.Dispose();
    }
}
