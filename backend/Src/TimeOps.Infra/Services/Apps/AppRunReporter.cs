using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Runs;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Secrets;
using RunStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Infra.Services.Apps;

/// <summary>
/// Application run state, like <see cref="RunReporter"/>: numbered lines pushed live in order and stored in chunks,
/// steps kept in <see cref="AppRun.StepsJson"/>. The engine reports through <see cref="IApplyReporter"/>; the
/// execution service opens its own steps (Connect, Render, Plan). One DB lock (scoped DbContext), one live queue.
/// </summary>
internal sealed class AppRunReporter : IApplyReporter, IAsyncDisposable
{
    private readonly AppRun _run;
    private readonly IAppRepository _apps;
    private readonly IRunEvents _events;
    private readonly ProvisioningOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly RunLogChunker _log;

    private readonly SemaphoreSlim _db = new(1, 1);
    private readonly object _lines = new();
    private readonly List<RunStepResponse> _steps;
    private readonly Channel<Func<Task>> _live = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _sender;
    private Task? _flusher;
    private int? _open;

    public AppRunReporter(AppRun run, IAppRepository apps, IRunEvents events, IRunLogBuffer buffer, ProvisioningOptions options,
        TimeProvider time, ILogger logger)
    {
        (_run, _apps, _events, _options, _time, _logger) = (run, apps, events, options, time, logger);
        _log = new RunLogChunker(run.Id, run.LastSeq, run.LogBytes, run.LogTruncated, buffer, options);
        _steps = [.. AppRunRecords.ReadSteps(run.StepsJson)];
        _sender = SendLiveAsync();
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public void Start() => _flusher = FlushLoopAsync();

    /// <summary>Workspace secret values the run resolved: masked in every line, step message and the run's error.</summary>
    public ValueMask Mask { get; set; } = ValueMask.None;

    /// <summary>Closes the open step as ok and starts <paramref name="name"/>.</summary>
    public async Task StepAsync(string name, CancellationToken ct)
    {
        await EndStepAsync(StepStatuses.Ok, null, ct);
        RunStepResponse step;
        lock (_lines)
        {
            step = new RunStepResponse(Guid.CreateVersion7(), _steps.Count + 1, StepKey(name), name, StepStatuses.Running, null, Now, null, null);
            _steps.Add(step);
            _open = _steps.Count - 1;
        }
        await SaveStepsAsync(ct);
        Publish(() => _events.StepAsync(_run.Id, step));
    }

    /// <summary>Finishes the open step (if any) with <paramref name="status"/> and a message (no values).</summary>
    public async Task EndStepAsync(string status, string? message, CancellationToken ct)
    {
        message = Mask.Mask(message);
        RunStepResponse step;
        lock (_lines)
        {
            if (_open is not { } index) return;
            var open = _steps[index];
            step = open with
            {
                Status = status,
                Message = message is null ? null : message.Length > ProvisionRunStep.MessageMaxLength ? message[..ProvisionRunStep.MessageMaxLength] : message,
                FinishedAt = Now,
                DurationMs = (int)(Now - open.StartedAt).TotalMilliseconds,
            };
            _steps[index] = step;
            _open = null;
        }
        await SaveStepsAsync(ct);
        Publish(() => _events.StepAsync(_run.Id, step));
    }

    public void Line(string text)
    {
        lock (_lines)
        {
            var stepId = _open is { } index ? _steps[index].Id : (Guid?)null;
            if (_log.Append(stepId, Mask.Mask(text)) is not { } line) return;
            Publish(() => _events.LineAsync(_run.Id, line)); // queued in sequence order (we hold the lock)
        }
    }

    /// <summary>
    /// Stores what is left, then the run's final state (after the flusher stopped). <paramref name="beforeSave"/> runs
    /// under the DB lock; if it throws, the run still finishes, as failed with <paramref name="recordFailed"/>.
    /// </summary>
    public async Task FinishAsync(RunStatus status, string? error, Action beforeSave, string recordFailed)
    {
        await StopFlusherAsync();
        await WithDbAsync(async () =>
        {
            await FlushLockedAsync(CancellationToken.None);
            try
            {
                beforeSave();
            }
            catch (Exception failure)
            {
                _logger.LogError(failure, "Recording the result of application run {RunId} failed", _run.Id);
                (status, error) = (RunStatus.Failed, recordFailed);
            }
            string steps;
            lock (_lines) steps = AppRunRecords.WriteSteps(_steps); // a step closed during a cancelled save is stored too
            _run.RecordSteps(steps);
            _run.Finish(status, Mask.Mask(error), Now);
            await _apps.SaveChangesAsync(CancellationToken.None);
        });
        Publish(() => _events.AppStatusAsync(_run.Id, _run.ToResponse()));
    }

    private Task SaveStepsAsync(CancellationToken ct) => WithDbAsync(async () =>
    {
        await FlushLockedAsync(ct);
        string json;
        lock (_lines) json = AppRunRecords.WriteSteps(_steps);
        _run.RecordSteps(json);
        await _apps.SaveChangesAsync(ct);
    });

    private static string StepKey(string name) => name.ToLowerInvariant().Replace(' ', '-');

    /// <summary>Caller holds the DB lock.</summary>
    private async Task FlushLockedAsync(CancellationToken ct)
    {
        (List<List<RunLogLine>> Chunks, long LastSeq, long Bytes, bool Truncated)? pending;
        lock (_lines) pending = _log.TakePending();
        if (pending is not { } taken) return;

        foreach (var chunk in taken.Chunks)
        {
            await _apps.AddRunLogAsync(new AppRunLog(_run.WorkspaceId, _run.Id, chunk[0].StepId, chunk[0].Seq, chunk[^1].Seq,
                string.Join('\n', chunk.Select(l => l.Text)), Now), ct);
        }
        _run.RecordLog(taken.LastSeq, taken.Bytes, taken.Truncated);
        await _apps.SaveChangesAsync(ct);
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
                    _logger.LogError(error, "Storing log lines of application run {RunId} failed", _run.Id);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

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
                _logger.LogWarning(error, "Sending a live event of application run {RunId} failed", _run.Id);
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
