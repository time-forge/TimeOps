using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Rendering;
using App = TimeOps.Domains.Entities.App;

namespace TimeOps.Infra.Services.Apps;

/// <summary>
/// Executes one claimed application run: Connect (SSH tunnel) → Render (helm / YAML) → Plan (dry run) → Apply → Wait for
/// health → Prune; uninstall: Connect → Delete → Wait for deletion. Runs the run's snapshot, never the application's
/// current source. Values reach only the renderer; logs, step messages and objects hold names and paths only.
/// </summary>
public sealed class AppRunExecutionService(
    IAppRepository apps,
    IClusterRepository clusters,
    IClusterConnector connector,
    IManifestRenderer renderer,
    IManifestApplier applier,
    IRunEvents events,
    IRunLogBuffer buffer,
    IRunCancellation cancellation,
    ISecretProtector secrets,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<AppRunExecutionService> logger) : IAppRunExecutionService
{
    private const string AppGone = "The application was deleted before the run started.";
    private const string ClusterGone = "The cluster no longer exists.";
    private const string CancelledStep = "Cancelled by a user.";
    private const string Stopped = "TimeOps stopped while the run was executing. Check the cluster, then start the run again.";
    private const string Unexpected = "The run failed unexpectedly. See the Api log for details.";
    private const char BuildMetadata = '+';
    private const string ConnectionLost = "The connection to the cluster was lost: ";
    private const string ConflictsFound = "The plan found conflicts: objects exist that this application does not manage. Nothing was applied. Enable \"adopt existing objects\" to take them over, or remove them.";
    private const string SourceUnreadable =
        "The application's YAML or values could not be decrypted (the encryption keys of this installation changed). Paste the source again on the application, then start a new run.";
    private const string RecordFailed = "The run finished but its result could not be recorded. See the Api log for details.";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>What the run produced, applied to the run and the application when it finishes.</summary>
    private sealed class Outcome
    {
        public IReadOnlyList<ObjectResult>? Objects { get; set; }
        public IReadOnlyList<InventoryItem>? Inventory { get; set; }
        public int? Revision { get; set; }
    }

    public async Task ExecuteAsync(Guid runId, CancellationToken ct)
    {
        var run = await apps.FindRunForExecutionAsync(runId, ct);
        if (run is null || run.Status != RunStatus.Running) return;

        await using (var reporter = new AppRunReporter(run, apps, events, buffer, options.Value, time, logger))
        {
            await events.AppStatusAsync(run.Id, run.ToResponse());
            var outcome = new Outcome();
            App? app = null;
            RunStatus status;
            string? error;
            try
            {
                app = await apps.FindAsync(run.WorkspaceId, run.AppId, ct);
                (status, error) = app is null ? (RunStatus.Failed, AppGone) : await RunAsync(run, app, reporter, outcome, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                (status, error) = cancellation.WasCancelledByUser(runId) ? (RunStatus.Cancelled, CancelledStep) : (RunStatus.Interrupted, Stopped);
            }
            catch (Exception lost) when (lost is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
            {
                // Tunnel dropped or the API client timed out (not our token): a failure, not a bug.
                (status, error) = (RunStatus.Failed, ConnectionLost + lost.Message);
            }
            catch (Exception unexpected)
            {
                logger.LogError(unexpected, "Application run {RunId} failed unexpectedly", runId);
                (status, error) = (RunStatus.Failed, Unexpected);
            }

            if (status != RunStatus.Succeeded) await reporter.EndStepAsync(StepStatuses.Failed, error, CancellationToken.None);
            else await reporter.EndStepAsync(StepStatuses.Ok, null, CancellationToken.None);
            await reporter.FinishAsync(status, status == RunStatus.Cancelled ? null : error, () => Record(run, app, outcome, status), RecordFailed);
        }
        buffer.Clear(run.Id);
    }

    private void Record(AppRun run, App? app, Outcome outcome, RunStatus status)
    {
        if (outcome.Objects is { } objects)
            run.RecordObjects(AppRunRecords.WriteObjects(objects), AppRunRecords.Count(objects, status == RunStatus.Failed));
        if (app is null || outcome.Inventory is not { } inventory) return;
        var json = AppRunRecords.WriteInventory(inventory);
        if (outcome.Revision is { } revision)
        {
            app.RecordApply(revision, json, inventory.Count, Now);
            run.RecordRevision(revision);
        }
        else
        {
            app.RecordInventory(json, inventory.Count);
        }
    }

    private async Task<(RunStatus, string?)> RunAsync(AppRun run, App app, AppRunReporter reporter, Outcome outcome, CancellationToken ct)
    {
        await reporter.StepAsync(AppRunSteps.Connect, ct);
        var cluster = await clusters.FindAsync(run.WorkspaceId, run.ClusterId, ct);
        if (cluster is null) return (RunStatus.Failed, ClusterGone);
        reporter.Line($"Connecting to cluster {cluster.Name}");
        IClusterSession session;
        try
        {
            session = await connector.OpenAsync(cluster, ct);
        }
        catch (ClusterConnectException error)
        {
            return (RunStatus.Failed, error.Message);
        }
        // The log flush timer starts only now: the connector's reads used the same scoped DbContext.
        reporter.Start();

        await using (session)
        {
            string kubeVersion;
            try
            {
                kubeVersion = await session.ServerVersionAsync(ct);
            }
            catch (Exception error) when (error is HttpRequestException or KubeApiException or k8s.Autorest.HttpOperationException)
            {
                return (RunStatus.Failed, $"The Kubernetes API did not answer: {TimeOps.Infra.Kubernetes.KubeConnectionErrors.Describe(error)}");
            }
            reporter.Line($"Kubernetes {kubeVersion}");

            var applyOptions = new ApplyOptions(app.Id, app.Revision + 1, run.Namespace, app.AdoptExisting, app.OverwriteSecrets,
                TimeSpan.FromSeconds(app.TimeoutSeconds));
            var previous = AppRunRecords.ReadInventory(app.InventoryJson);

            if (run.Mode == AppRunMode.Uninstall)
            {
                var removed = await Guard(() => applier.UninstallAsync(session, previous, applyOptions, reporter, ct), outcome);
                outcome.Objects = removed.Results;
                outcome.Inventory = removed.Inventory;
                return removed.Succeeded ? (RunStatus.Succeeded, null) : (RunStatus.Failed, removed.Error);
            }

            await reporter.StepAsync(AppRunSteps.Render, ct);
            // Decrypted in memory for the renderer only; the rendered manifests are never stored.
            var source = secrets.Reveal(run.WorkspaceId, run.YamlCiphertext, run.ValuesCiphertext);
            if (source.Unreadable) return (RunStatus.Failed, SourceUnreadable);
            RenderResult rendered;
            try
            {
                rendered = await renderer.RenderAsync(new RenderRequest(ToSource(run.SourceType), run.AppName, run.Namespace, run.RepoUrl,
                    ChartReference(run), run.Version, source.ValuesYaml, source.Yaml, kubeVersion.Split(BuildMetadata)[0]), ct);
            }
            catch (RenderException error)
            {
                return (RunStatus.Failed, error.Message);
            }
            var tracked = previous.Concat(rendered.Manifests.Where(m => m.Hook is null)
                    .Select(m => new InventoryItem(m.ApiVersion, m.Kind, m.Namespace ?? run.Namespace, m.Name)))
                .DistinctBy(i => i.Key, StringComparer.Ordinal).ToList();
            if (!AppRunRecords.FitsInventory(tracked))
                return (RunStatus.Failed, $"The render has too many objects ({rendered.Manifests.Count}) for TimeOps to track. Nothing was applied.");
                        reporter.Line(rendered.HelmVersion is null
                ? $"Rendered {rendered.Manifests.Count} objects"
                : $"Rendered {rendered.Manifests.Count} objects (helm {rendered.HelmVersion})");

            await reporter.StepAsync(AppRunSteps.Plan, ct);
            var plan = await applier.PlanAsync(session, rendered.Manifests, previous, applyOptions, reporter, ct);
            outcome.Objects = plan.Results;
            if (!plan.Succeeded) return (RunStatus.Failed, plan.Error);
            if (run.Mode == AppRunMode.Plan) return (RunStatus.Succeeded, null);
            // The plan already knows: an apply must not write the objects ordered before a conflict.
            if (plan.Results.Any(r => r.Action == ObjectAction.Conflict)) return (RunStatus.Failed, ConflictsFound);

            var applied = await Guard(() => applier.ApplyAsync(session, rendered.Manifests, previous, applyOptions, reporter, ct), outcome);
            outcome.Objects = applied.Results;
            outcome.Inventory = applied.Inventory;
            if (!applied.Succeeded) return (RunStatus.Failed, applied.Error);
            outcome.Revision = applyOptions.Revision;
            return (RunStatus.Succeeded, null);
        }
    }

    /// <summary>
    /// An apply / uninstall that aborted after writing still records what it did (inventory = previous ∪ applied), then
    /// the original exception decides the status (cancelled, interrupted, connection lost).
    /// </summary>
    private static async Task<ApplyOutcome> Guard(Func<Task<ApplyOutcome>> action, Outcome outcome)
    {
        try
        {
            return await action();
        }
        catch (ApplyAbortedException aborted)
        {
            outcome.Objects = aborted.Partial.Results;
            outcome.Inventory = aborted.Partial.Inventory;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(aborted.InnerException!);
            throw;
        }
    }

    /// <summary>OCI charts are addressed by their <c>oci://</c> reference (repo URL, plus the chart name when given).</summary>
    private static string? ChartReference(AppRun run) =>
        run.SourceType != AppSourceType.Oci ? run.Chart
        : string.IsNullOrWhiteSpace(run.Chart) ? run.RepoUrl
        : $"{run.RepoUrl!.TrimEnd('/')}/{run.Chart}";

    private static ChartSourceType ToSource(AppSourceType source) => source switch
    {
        AppSourceType.Oci => ChartSourceType.Oci,
        AppSourceType.Yaml => ChartSourceType.Yaml,
        _ => ChartSourceType.HelmRepo,
    };
}
