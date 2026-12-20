using System.Globalization;
using FluentResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Builds;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Pipelines;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using BuildSourceKind = TimeOps.Contracts.Builds.BuildSourceKind;
using ContractRunStatus = TimeOps.Contracts.Runs.RunStatus;
using PipelineStepStatus = TimeOps.Domains.Entities.PipelineStepStatus;

namespace TimeOps.Infra.Services.Pipelines;

/// <summary>
/// Executes a claimed pipeline run: resolves every commit, then starts one build after the other and waits for each. The
/// builds are ordinary build runs with their own worker, host lock and log; this only reads their status.
/// </summary>
public sealed class PipelineRunExecutionService(
    IPipelineRunRepository runs,
    IBuildSources sources,
    IServiceScopeFactory scopes,
    IRunCancellation cancellation,
    IPipelineEvents events,
    TimeProvider time,
    ILogger<PipelineRunExecutionService> logger) : IPipelineRunExecutionService
{
    private const string Stopped = "TimeOps stopped while this run was in progress. Start a new run.";
    private const string Unexpected = "An unexpected error stopped the run. The TimeOps log has the details.";
    private const string SourceFailedFormat = "Source '{0}': {1}";
    private const string StepFailedFormat = "Step '{0}' failed: {1}";
    private const string StepCancelledFormat = "The build of step '{0}' was cancelled.";
    private const string WaitingFormat = "Waiting: {0}";
    private const string StillBusyFormat = "Gave up after {0} minutes. {1}";
    private const string BuildEndedFormat = "The build ended as {0}.";
    private const string BuildGone = "The build no longer exists.";
    private const string TriggeredByFormat = "{0} (pipeline {1} #{2})";
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BusyHostLimit = TimeSpan.FromMinutes(30);
    /// <summary>How long a cancelled run waits for its build to stop (TERM to docker on the host).</summary>
    private static readonly TimeSpan CancelBuildLimit = TimeSpan.FromMinutes(1);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static string Format(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);

    /// <summary>How a step, and the run when it did not succeed, ended.</summary>
    private sealed record End(PipelineStepStatus Status, string? Message);

    public async Task ExecuteAsync(Guid runId, CancellationToken ct)
    {
        if (await runs.FindForExecutionAsync(runId, ct) is not var (run, steps) || run.Status != RunStatus.Running) return;
        await events.StatusAsync(run.Id, run.ToResponse());

        RunStatus status;
        string? error;
        try
        {
            (status, error) = await RunAsync(run, steps, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            (status, error) = cancellation.WasCancelledByUser(runId) ? (RunStatus.Cancelled, null) : (RunStatus.Interrupted, Stopped);
        }
        catch (Exception unexpected)
        {
            logger.LogError(unexpected, "Pipeline run {RunId} failed unexpectedly", runId);
            (status, error) = (RunStatus.Failed, Unexpected);
        }
        await FinishAsync(run, steps, status, error);
    }

    private async Task<(RunStatus, string?)> RunAsync(PipelineRun run, IReadOnlyList<PipelineRunStep> steps, CancellationToken ct)
    {
        var definition = PipelineParser.Parse(run.Yaml);
        if (await ResolveCommitsAsync(run, ct) is { } unresolved) return (RunStatus.Failed, unresolved);

        var commits = PipelineRunRecords.ReadSources(run.CommitsJson).ToDictionary(s => s.Name);
        foreach (var (step, build) in steps.Zip(definition.Steps))
        {
            step.Start(Now);
            await SaveAsync(run, step);
            var source = commits[build.Source];
            var end = await BuildAsync(run, step, new StartBuildRequest(BuildSourceKind.Repository, run.DockerHostId, source.RepositoryId, source.Commit,
                DockerfilePath: build.Dockerfile, ContextPath: build.Context, ImageName: build.Image, ImageTag: run.Tag), ct);
            step.Finish(end.Status, end.Message, Now);
            await SaveAsync(run, step);
            if (end.Status == PipelineStepStatus.Cancelled) return (RunStatus.Failed, Format(StepCancelledFormat, step.Name));
            if (end.Status != PipelineStepStatus.Succeeded) return (RunStatus.Failed, Format(StepFailedFormat, step.Name, end.Message ?? string.Empty));
        }
        return (RunStatus.Succeeded, null);
    }

    /// <summary>Every commit before the first build, so a push in between changes nothing; the error, or null.</summary>
    private async Task<string?> ResolveCommitsAsync(PipelineRun run, CancellationToken ct)
    {
        var resolved = new List<PipelineRunSourceResponse>();
        foreach (var source in PipelineRunRecords.ReadSources(run.CommitsJson))
        {
            try
            {
                var revision = source.Commit ?? source.Branch ?? App.DefaultSourceRevision;
                resolved.Add(source with { Commit = await sources.ResolveAsync(run.WorkspaceId, new BuildSource.Repository(source.RepositoryId, revision), ct) });
            }
            catch (BuildSourceException error)
            {
                return Format(SourceFailedFormat, source.Name, error.Message);
            }
        }
        run.RecordCommits(PipelineRunRecords.Write(resolved));
        await runs.SaveChangesAsync(CancellationToken.None);
        await events.StatusAsync(run.Id, run.ToResponse());
        return null;
    }

    private async Task<End> BuildAsync(PipelineRun run, PipelineRunStep step, StartBuildRequest request, CancellationToken ct)
    {
        var started = await StartBuildAsync(run, step, request, ct);
        if (started.IsFailed) return new End(PipelineStepStatus.Failed, started.Errors[0].Message);
        var build = started.Value;
        try
        {
            step.Note(null);
            step.RecordChildren(PipelineRunRecords.Write(
                [new PipelineStepChildResponse(PipelineStepChildKind.Build, build.Id, build.ImageName + ':' + run.Tag)]));
            await SaveAsync(run, step);
            while (true)
            {
                var current = await WithBuildsAsync(builds => builds.GetAsync(run.WorkspaceId, build.Id, ct));
                if (current.IsFailed) return new End(PipelineStepStatus.Failed, BuildGone);
                switch (current.Value.Run.Status)
                {
                    case ContractRunStatus.Queued or ContractRunStatus.Running:
                        await Task.Delay(PollInterval, time, ct);
                        break;
                    case ContractRunStatus.Succeeded:
                        return new End(PipelineStepStatus.Succeeded, null);
                    case ContractRunStatus.Cancelled:
                        return new End(PipelineStepStatus.Cancelled, null);
                    case var other:
                        return new End(PipelineStepStatus.Failed,
                            current.Value.Run.ErrorMessage ?? Format(BuildEndedFormat, other.ToString().ToLowerInvariant()));
                }
            }
        }
        // TimeOps stopping: the build worker interrupts its own runs. Anything else must not leave a build nobody waits for.
        catch when (!ct.IsCancellationRequested || cancellation.WasCancelledByUser(run.Id))
        {
            await CancelBuildAsync(run, build.Id);
            throw;
        }
    }

    /// <summary>Starts the build; while the host builds something else, waits for its turn.</summary>
    private async Task<Result<BuildRunResponse>> StartBuildAsync(PipelineRun run, PipelineRunStep step, StartBuildRequest request, CancellationToken ct)
    {
        var triggeredBy = Format(TriggeredByFormat, run.TriggeredBy, run.PipelineName, run.Number);
        var giveUpAt = Now + BusyHostLimit;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            // Not cancellable: a build that was saved must be known here, or a cancel would leave it running.
            var started = await WithBuildsAsync(builds => builds.StartAsync(run.WorkspaceId, request, triggeredBy, CancellationToken.None));
            if (started.IsSuccess || (started.Errors[0] as AppError)?.Code != BuildErrors.Codes.HostBusy) return started;

            var busy = started.Errors[0].Message;
            if (Now >= giveUpAt) return BuildErrors.HostStillBusy(Format(StillBusyFormat, BusyHostLimit.TotalMinutes, busy));
            var waiting = Format(WaitingFormat, busy);
            if (step.Message != waiting)
            {
                step.Note(waiting);
                await SaveAsync(run, step);
            }
            await Task.Delay(PollInterval, time, ct);
        }
    }

    /// <summary>Cancels the build and waits until it ended; asked again, because a build just claimed cannot be cancelled yet.</summary>
    private async Task CancelBuildAsync(PipelineRun run, Guid buildId)
    {
        try
        {
            var giveUpAt = Now + CancelBuildLimit;
            while (Now < giveUpAt)
            {
                await WithBuildsAsync(builds => builds.CancelAsync(run.WorkspaceId, buildId, CancellationToken.None));
                var current = await WithBuildsAsync(builds => builds.GetAsync(run.WorkspaceId, buildId, CancellationToken.None));
                if (current.IsFailed || current.Value.Run.Status is not (ContractRunStatus.Queued or ContractRunStatus.Running)) return;
                await Task.Delay(PollInterval, time, CancellationToken.None);
            }
            logger.LogWarning("Build {BuildId} of pipeline run {RunId} did not stop in time", buildId, run.Id);
        }
        catch (Exception error)
        {
            logger.LogError(error, "Cancelling build {BuildId} of pipeline run {RunId} failed", buildId, run.Id);
        }
    }

    /// <summary>
    /// A scope per call: the build service shares its scope's DbContext, whose tracked entities would answer with an old status
    /// and which forgets this run when a start loses the host.
    /// </summary>
    private async Task<T> WithBuildsAsync<T>(Func<IBuildService, Task<T>> call)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<IBuildService>());
    }

    private async Task SaveAsync(PipelineRun run, PipelineRunStep step)
    {
        await runs.SaveChangesAsync(CancellationToken.None);
        await events.StepAsync(run.Id, step.ToResponse(run.Status));
    }

    private async Task FinishAsync(PipelineRun run, IReadOnlyList<PipelineRunStep> steps, RunStatus status, string? error)
    {
        var open = steps.Where(s => !s.IsEnded).ToList();
        foreach (var step in open)
        {
            if (step.Status == PipelineStepStatus.Pending) step.Finish(PipelineStepStatus.Skipped, null, Now);
            else step.Finish(status switch
            {
                RunStatus.Cancelled => PipelineStepStatus.Cancelled,
                RunStatus.Interrupted => PipelineStepStatus.Interrupted,
                _ => PipelineStepStatus.Failed,
            }, error, Now);
        }
        run.Finish(status, error, Now);
        await runs.SaveChangesAsync(CancellationToken.None);
        foreach (var step in open) await events.StepAsync(run.Id, step.ToResponse(run.Status));
        await events.StatusAsync(run.Id, run.ToResponse());
    }
}
