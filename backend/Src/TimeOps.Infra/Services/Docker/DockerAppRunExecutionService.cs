using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Runs;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// Executes one claimed Docker application run from its snapshot: Connect → Check Docker → Validate (plan) / Write compose
/// file → Pull images → Start services (apply) / Stop services (uninstall) → Status. The compose file reaches only the
/// engine's script (base64, never logged); the log holds docker's own output.
/// </summary>
public sealed class DockerAppRunExecutionService(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    DockerHostSessions sessions,
    IRunEvents events,
    IRunLogBuffer buffer,
    IRunCancellation cancellation,
    ISecretProtector secrets,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<DockerAppRunExecutionService> logger) : IDockerAppRunExecutionService
{
    private const string AppGone = "The Docker application was deleted before the run started.";
    private const string HostGone = "The Docker host no longer exists.";
    private const string ComposeUnreadable =
        "The run's compose file could not be decrypted (the encryption keys of this installation changed). Paste it again on the application, then start a new run.";
    private const string CancelledStep = "Cancelled by a user.";
    private const string Stopped = "TimeOps stopped while the run was executing. Check the host, then start the run again.";
    private const string Unexpected = "The run failed unexpectedly. See the Api log for details.";
    private const string ConnectionLost = "The connection to the Docker host was lost: ";
    private const string RecordFailed = "The run finished but its result could not be recorded. See the Api log for details.";
    private const string ErrorPrefix = "! ";
    private const string ConnectedFormat = "Connected to {0} ({1}) as {2}";
    private const string VersionsFormat = "Docker {0}, Compose {1}{2}";
    private const string ThroughSudo = " (through sudo -n)";
    private const string ServicesFormat = "Services: {0}";
    private const string ImagesFormat = "Images: {0}";
    private const string ProjectFreeFormat = "Project '{0}' is free or already managed by TimeOps.";
    private const string WrittenFormat = "~/{0}/{1}/{2} written (mode 600)";
    private const string KeptLine = "Volumes and the project directory were kept.";
    private const string ContainerFormat = "{0}: {1}{2}, {3}, {4}";
    private const string HealthFormat = " ({0})";
    private const string NoContainersLine = "No containers.";
    private const string ListSeparator = ", ";
    private const string ChangeFormat = "{0,-9} {1} {2}";
    private const string NoChangesLine = "Nothing to change.";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static string Format(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);

    private sealed class Outcome
    {
        public IReadOnlyList<ContainerInfo>? Containers { get; set; }

        /// <summary>What <c>compose up --dry-run</c> reported (plan and apply).</summary>
        public IReadOnlyList<PlannedChange>? Changes { get; set; }
    }

    public async Task ExecuteAsync(Guid runId, CancellationToken ct)
    {
        var run = await apps.FindRunForExecutionAsync(runId, ct);
        if (run is null || run.Status != RunStatus.Running) return;

        await using (var reporter = new DockerAppRunReporter(run, apps, events, buffer, options.Value, time, logger))
        {
            reporter.Start();
            await events.DockerAppStatusAsync(run.Id, run.ToResponse());
            var outcome = new Outcome();
            DockerApp? app = null;
            RunStatus status;
            string? error;
            try
            {
                app = await apps.FindAsync(run.WorkspaceId, run.AppId, ct);
                (status, error) = app is null ? (RunStatus.Failed, AppGone) : await RunAsync(run, reporter, outcome, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                (status, error) = cancellation.WasCancelledByUser(runId) ? (RunStatus.Cancelled, CancelledStep) : (RunStatus.Interrupted, Stopped);
            }
            catch (DockerCommandException failed)
            {
                (status, error) = (RunStatus.Failed, failed.Message);
            }
            catch (DockerHostConnectException failed)
            {
                (status, error) = (RunStatus.Failed, failed.Message);
            }
            catch (Exception lost) when (lost is IOException or TimeoutException or OperationCanceledException)
            {
                // SSH dropped or a command timed out (not our token): a failure, not a bug.
                (status, error) = (RunStatus.Failed, ConnectionLost + lost.Message);
            }
            catch (Exception unexpected)
            {
                logger.LogError(unexpected, "Docker application run {RunId} failed unexpectedly", runId);
                (status, error) = (RunStatus.Failed, Unexpected);
            }

            if (status != RunStatus.Succeeded) await reporter.EndStepAsync(StepStatuses.Failed, error, CancellationToken.None);
            else await reporter.EndStepAsync(StepStatuses.Ok, null, CancellationToken.None);
            await reporter.FinishAsync(status, status == RunStatus.Cancelled ? null : error, () => Record(run, app, outcome, status), RecordFailed);
        }
        buffer.Clear(run.Id);
    }

    private void Record(DockerAppRun run, DockerApp? app, Outcome outcome, RunStatus status)
    {
        if (outcome.Changes is { } changes) run.RecordChanges(DockerMappings.WriteChanges(changes));
        if (outcome.Containers is { } containers)
        {
            var json = DockerMappings.WriteContainers(containers);
            run.RecordContainers(json);
            app?.RecordContainers(json, Now);
        }
        if (app is null || status != RunStatus.Succeeded) return;
        switch (run.Mode)
        {
            case DockerAppRunMode.Apply:
                var revision = app.Revision + 1;
                app.RecordApply(revision, Now);
                run.RecordRevision(revision);
                break;
            case DockerAppRunMode.Uninstall:
                app.RecordUninstall();
                break;
        }
    }

    private async Task<(RunStatus, string?)> RunAsync(DockerAppRun run, DockerAppRunReporter reporter, Outcome outcome, CancellationToken ct)
    {
        await reporter.StepAsync(DockerAppRunSteps.Connect, ct);
        var host = await hosts.FindAsync(run.WorkspaceId, run.DockerHostId, ct);
        if (host is null) return (RunStatus.Failed, HostGone);
        string? compose = null;
        if (run.Mode != DockerAppRunMode.Uninstall)
        {
            // Decrypted in memory for the script only; never logged.
            compose = secrets.RevealCompose(run.WorkspaceId, run.ComposeCiphertext);
            if (compose is null) return (RunStatus.Failed, ComposeUnreadable);
        }

        await using var session = await sessions.OpenAsync(host, ct);
        reporter.Line(Format(ConnectedFormat, session.Server.Name, session.Server.Host, session.Server.Username));
        var client = session.Client;
        var project = new ComposeProject(run.AppName);
        void Log(string line, bool isError) => reporter.Line(isError ? ErrorPrefix + line : line);

        await reporter.StepAsync(DockerAppRunSteps.CheckDocker, ct);
        var versions = await client.CheckAsync(ct);
        reporter.Line(Format(VersionsFormat, versions.DockerVersion, versions.ComposeVersion, versions.UsesSudo ? ThroughSudo : ""));

        var longTimeout = TimeSpan.FromSeconds(run.TimeoutSeconds) + options.Value.DefaultStepTimeout;
        switch (run.Mode)
        {
            case DockerAppRunMode.Plan:
                await reporter.StepAsync(DockerAppRunSteps.Validate, ct);
                var plan = await client.ValidateAsync(project, compose!, Log, ct);
                reporter.Line(Format(ServicesFormat, string.Join(ListSeparator, plan.Services)));
                reporter.Line(Format(ImagesFormat, string.Join(ListSeparator, plan.Images)));
                await client.EnsureOwnedAsync(project, ct);
                reporter.Line(Format(ProjectFreeFormat, project.Name));
                await PlanChangesAsync(client, project, compose!, reporter, outcome, ct);
                break;

            case DockerAppRunMode.Apply:
                await reporter.StepAsync(DockerAppRunSteps.Validate, ct);
                await client.ValidateAsync(project, compose!, Log, ct);
                await client.EnsureOwnedAsync(project, ct);
                await PlanChangesAsync(client, project, compose!, reporter, outcome, ct);
                await reporter.StepAsync(DockerAppRunSteps.Write, ct);
                await client.WriteAsync(project, compose!, ct);
                reporter.Line(Format(WrittenFormat, ComposeProject.BaseDirectory, project.Name, ComposeProject.ComposeFileName));
                await reporter.StepAsync(DockerAppRunSteps.Pull, ct);
                await client.PullAsync(project, longTimeout, Log, ct);
                await reporter.StepAsync(DockerAppRunSteps.Up, ct);
                await client.UpAsync(project, run.TimeoutSeconds, Log, ct);
                break;

            case DockerAppRunMode.Uninstall:
                await client.EnsureOwnedAsync(project, ct);
                await reporter.StepAsync(DockerAppRunSteps.Down, ct);
                await client.DownAsync(project, longTimeout, Log, ct);
                reporter.Line(KeptLine);
                break;
        }

        await reporter.StepAsync(DockerAppRunSteps.Status, ct);
        var containers = await client.PsAsync(project, ct);
        outcome.Containers = containers;
        foreach (var c in containers)
            reporter.Line(Format(ContainerFormat, c.Service, c.State, c.Health.Length > 0 ? Format(HealthFormat, c.Health) : "", c.Image, c.Status));
        if (containers.Count == 0) reporter.Line(NoContainersLine);
        return (RunStatus.Succeeded, null);
    }

    /// <summary>The "Plan changes" step: <c>compose up --dry-run</c>, one log line per change (compose's own lines are not logged).</summary>
    private static async Task PlanChangesAsync(DockerClient client, ComposeProject project, string compose, DockerAppRunReporter reporter, Outcome outcome,
        CancellationToken ct)
    {
        await reporter.StepAsync(DockerAppRunSteps.Plan, ct);
        var changes = await client.DryRunAsync(project, compose, (_, _) => { }, ct);
        outcome.Changes = changes;
        foreach (var change in changes)
            reporter.Line(Format(ChangeFormat, change.Action.ToString().ToLowerInvariant(), change.Kind.ToString().ToLowerInvariant(), change.Name));
        if (changes.Count == 0) reporter.Line(NoChangesLine);
    }
}
