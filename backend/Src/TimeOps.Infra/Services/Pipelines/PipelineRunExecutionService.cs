using System.Globalization;
using FluentResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Builds;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Application.Features.Variables;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Pipelines;
using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using BuildSourceKind = TimeOps.Contracts.Builds.BuildSourceKind;
using ContractRunStatus = TimeOps.Contracts.Runs.RunStatus;
using DockerAppRunMode = TimeOps.Contracts.Docker.DockerAppRunMode;
using PipelineStepStatus = TimeOps.Domains.Entities.PipelineStepStatus;

namespace TimeOps.Infra.Services.Pipelines;

/// <summary>
/// Executes a claimed pipeline run: resolves every commit, then takes one step after the other. A step starts ordinary runs
/// (a build, applies of Docker applications) with their own worker, host lock and log; this only reads their status.
/// </summary>
public sealed class PipelineRunExecutionService(
    IPipelineRunRepository runs,
    IBuildSources sources,
    PipelineFileReader files,
    IDockerAppRepository apps,
    IEnvironmentRepository environments,
    IServiceScopeFactory scopes,
    IRunCancellation cancellation,
    IPipelineEvents events,
    IRunEvents runEvents,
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
    private const string AppFailedFormat = "Application '{0}': {1}";
    private const string AppCancelledFormat = "Application '{0}': its apply was cancelled.";
    private const string AlreadyAppliedFormat = " Already applied by this step: {0}.";
    private const string NotConfirmedFormat =
        "'{0}' is in the protected environment '{1}', which nobody confirmed when this run started. Nothing was applied by this step.";
    private const string RunGone = "The run no longer exists.";
    private const string RunEndedFormat = "The run ended as {0}.";
    private const string WaitingForHost = "Waiting: the Docker host is busy with another run.";
    private const string ListSeparator = ", ";
    private const string TriggeredByFormat = "{0} (pipeline {1} #{2})";
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BusyHostLimit = TimeSpan.FromMinutes(30);
    /// <summary>How long a cancelled run waits for its build to stop (TERM to docker on the host).</summary>
    private static readonly TimeSpan CancelBuildLimit = TimeSpan.FromMinutes(1);
    /// <summary>A queued apply normally starts at once; only a longer wait is worth telling.</summary>
    private static readonly TimeSpan QueuedNoteAfter = TimeSpan.FromSeconds(3);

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
        // The version of an earlier run: it is built already.
        var deployOnly = run.DeployOfRunId is not null;
        if (!deployOnly && await ResolveCommitsAsync(run, ct) is { } unresolved) return (RunStatus.Failed, unresolved);

        var commits = PipelineRunRecords.ReadSources(run.CommitsJson).ToDictionary(s => s.Name);
        foreach (var (step, defined) in steps.Zip(definition.Steps.Where(s => !deployOnly || s is PipelineDeployStep)))
        {
            step.Start(Now);
            await SaveAsync(run, step);
            var end = defined switch
            {
                PipelineBuildStep build => await BuildAsync(run, step, new StartBuildRequest(BuildSourceKind.Repository, run.DockerHostId,
                    commits[build.Source].RepositoryId, commits[build.Source].Commit, DockerfilePath: build.Dockerfile, ContextPath: build.Context,
                    ImageName: build.Image, ImageTag: run.Tag), ct),
                PipelineDeployStep deploy => await DeployAsync(run, step, deploy, ct),
                _ => throw new InvalidOperationException($"Unknown step type '{defined.Type}'."),
            };
            step.Finish(end.Status, end.Message, Now);
            await SaveAsync(run, step);
            if (end is { Status: PipelineStepStatus.Cancelled, Message: null }) return (RunStatus.Failed, Format(StepCancelledFormat, step.Name));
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

    /// <summary>
    /// Sets the variable, then applies the applications in the order of the file, each only after the one before it runs well.
    /// What was applied stays applied when a later one fails.
    /// </summary>
    private async Task<End> DeployAsync(PipelineRun run, PipelineRunStep step, PipelineDeployStep deploy, CancellationToken ct)
    {
        // Everything is looked up again before the first change: the builds may have taken long.
        var found = await files.FindDeployAsync(run.WorkspaceId, run.DockerHostId, run.DockerHostName, deploy, ct);
        if (found.IsFailed) return new End(PipelineStepStatus.Failed, found.Errors[0].Message);
        var approved = run.ApprovedEnvironments();
        var protectedOnes = (await environments.ListAsync(run.WorkspaceId, ct)).Where(e => e.Protected).ToDictionary(e => e.Id);
        foreach (var app in found.Value.Apps)
            if (app.EnvironmentId is { } id && protectedOnes.TryGetValue(id, out var environment) && !approved.Contains(id))
                return new End(PipelineStepStatus.Failed, Format(NotConfirmedFormat, app.Name, environment.Name));

        var triggeredBy = TriggeredBy(run);
        if (deploy.Variable is { } variable && await SetVariableAsync(run, found.Value.Group!.Id, variable.Name, triggeredBy, ct) is { } refused)
            return new End(PipelineStepStatus.Failed, refused);

        var children = new List<PipelineStepChildResponse>();
        foreach (var app in found.Value.Apps)
        {
            var confirm = app.EnvironmentId is { } id ? protectedOnes.GetValueOrDefault(id)?.Name : null;
            var end = await ApplyAsync(run, step, app, confirm, triggeredBy, children, ct);
            if (end.Status == PipelineStepStatus.Succeeded) continue;
            var applied = found.Value.Apps.TakeWhile(a => a.Id != app.Id).Select(a => a.Name).ToList();
            return applied.Count == 0 ? end : end with { Message = end.Message + Format(AlreadyAppliedFormat, string.Join(ListSeparator, applied)) };
        }
        return new End(PipelineStepStatus.Succeeded, null);
    }

    /// <summary>The error, or null. Through the variable service, so it is checked and audited as any change.</summary>
    private async Task<string?> SetVariableAsync(PipelineRun run, Guid groupId, string name, string actor, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var variables = scope.ServiceProvider.GetRequiredService<IVariableService>();
        var current = await scope.ServiceProvider.GetRequiredService<IWorkspaceVariableRepository>().FindByNameAsync(run.WorkspaceId, groupId, name, ct);
        if (current?.Value == run.Tag) return null;
        var saved = current is null
            ? await variables.CreateAsync(run.WorkspaceId, new CreateVariableRequest(name, run.Tag, null, groupId), actor, ct)
            : await variables.UpdateAsync(run.WorkspaceId, current.Id, new UpdateVariableRequest(run.Tag, current.Description), actor, ct);
        return saved.IsFailed ? saved.Errors[0].Message : null;
    }

    private async Task<End> ApplyAsync(PipelineRun run, PipelineRunStep step, DockerApp app, string? confirm, string triggeredBy,
        List<PipelineStepChildResponse> children, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Not cancellable: a run that was saved must be known here, or a cancel would leave it running.
        var started = await WithAsync<IDockerAppRunService, Result<DockerAppRunResponse>>(service => service.StartApprovedAsync(run.WorkspaceId, app.Id,
            new StartDockerAppRunRequest(DockerAppRunMode.Apply, ConfirmEnvironment: confirm), triggeredBy, CancellationToken.None));
        if (started.IsFailed) return new End(PipelineStepStatus.Failed, Format(AppFailedFormat, app.Name, started.Errors[0].Message));
        var apply = started.Value.Id;
        try
        {
            children.Add(new PipelineStepChildResponse(PipelineStepChildKind.DockerApp, apply, app.Name));
            step.RecordChildren(PipelineRunRecords.Write(children));
            await SaveAsync(run, step);
            var noteAt = Now + QueuedNoteAfter;
            while (true)
            {
                var status = await apps.FindRunStatusAsync(run.WorkspaceId, apply, ct);
                if (status is RunStatus.Queued or RunStatus.Running)
                {
                    var note = status == RunStatus.Queued && Now >= noteAt ? WaitingForHost : null;
                    if (step.Message != note)
                    {
                        step.Note(note);
                        await SaveAsync(run, step);
                    }
                    await Task.Delay(PollInterval, time, ct);
                    continue;
                }
                step.Note(null);
                if (status == RunStatus.Succeeded) return new End(PipelineStepStatus.Succeeded, null);
                if (status == RunStatus.Cancelled) return new End(PipelineStepStatus.Cancelled, Format(AppCancelledFormat, app.Name));
                var ended = await WithAsync<IDockerAppRunService, Result<DockerAppRunDetailResponse>>(s => s.GetAsync(run.WorkspaceId, apply, ct));
                var reason = ended.IsFailed ? RunGone
                    : ended.Value.Run.ErrorMessage ?? Format(RunEndedFormat, ended.Value.Run.Status.ToString().ToLowerInvariant());
                return new End(PipelineStepStatus.Failed, Format(AppFailedFormat, app.Name, reason));
            }
        }
        // TimeOps stopping: the Docker worker interrupts a running apply, but a queued one would start after the restart.
        catch when (ct.IsCancellationRequested && !cancellation.WasCancelledByUser(run.Id))
        {
            await TryCancelQueuedApplyAsync(run, apply);
            throw;
        }
        catch
        {
            await CancelApplyAsync(run, apply);
            throw;
        }
    }

    /// <summary>Without <c>IDockerAppRunService.CancelAsync</c>: that one asks who is signed in.</summary>
    private async Task<bool> TryCancelQueuedApplyAsync(PipelineRun run, Guid apply)
    {
        if (!await apps.TryCancelQueuedRunAsync(run.WorkspaceId, apply, Now, CancellationToken.None)) return false;
        var cancelled = await WithAsync<IDockerAppRunService, Result<DockerAppRunDetailResponse>>(
            s => s.GetAsync(run.WorkspaceId, apply, CancellationToken.None));
        if (cancelled.IsSuccess) await runEvents.DockerAppStatusAsync(apply, cancelled.Value.Run);
        return true;
    }

    private Task CancelApplyAsync(PipelineRun run, Guid apply) => CancelChildAsync(run, apply, async () =>
    {
        if (!await TryCancelQueuedApplyAsync(run, apply)) cancellation.Cancel(apply);
        return await apps.FindRunStatusAsync(run.WorkspaceId, apply, CancellationToken.None) is not (RunStatus.Queued or RunStatus.Running);
    });

    private static string TriggeredBy(PipelineRun run) => Format(TriggeredByFormat, run.TriggeredBy, run.PipelineName, run.Number);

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
        var triggeredBy = TriggeredBy(run);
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

    private Task CancelBuildAsync(PipelineRun run, Guid buildId) => CancelChildAsync(run, buildId, async () =>
    {
        await WithBuildsAsync(builds => builds.CancelAsync(run.WorkspaceId, buildId, CancellationToken.None));
        var current = await WithBuildsAsync(builds => builds.GetAsync(run.WorkspaceId, buildId, CancellationToken.None));
        return current.IsFailed || current.Value.Run.Status is not (ContractRunStatus.Queued or ContractRunStatus.Running);
    });

    /// <summary>
    /// Cancels a run this one started and waits until it ended; asked again, because a run just claimed cannot be cancelled yet.
    /// </summary>
    /// <param name="cancelOnce">True when the run has ended.</param>
    private async Task CancelChildAsync(PipelineRun run, Guid childId, Func<Task<bool>> cancelOnce)
    {
        try
        {
            var giveUpAt = Now + CancelBuildLimit;
            while (Now < giveUpAt)
            {
                if (await cancelOnce()) return;
                await Task.Delay(PollInterval, time, CancellationToken.None);
            }
            logger.LogWarning("Run {ChildId}, started by pipeline run {RunId}, did not stop in time", childId, run.Id);
        }
        catch (Exception error)
        {
            logger.LogError(error, "Cancelling run {ChildId}, started by pipeline run {RunId}, failed", childId, run.Id);
        }
    }

    /// <summary>
    /// A scope per call: the service shares its scope's DbContext, whose tracked entities would answer with an old status
    /// and which forgets this run when a start loses the host.
    /// </summary>
    private async Task<T> WithAsync<TService, T>(Func<TService, Task<T>> call) where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private Task<T> WithBuildsAsync<T>(Func<IBuildService, Task<T>> call) => WithAsync(call);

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
