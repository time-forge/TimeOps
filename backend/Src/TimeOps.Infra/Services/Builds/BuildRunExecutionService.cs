using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Builds;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Settings;
using TimeOps.Builds;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Builds;

namespace TimeOps.Infra.Services.Builds;

/// <summary>
/// Executes one claimed build: Fetch source → Connect → Build image (<see cref="ImageBuilder"/>, image loaded into the
/// host's Docker). The engine masks its own output; the checkout is removed in <c>finally</c>.
/// </summary>
public sealed class BuildRunExecutionService(
    IBuildRunRepository builds,
    IBuildSources sources,
    IBuildHosts hosts,
    IBuildEvents events,
    IRunLogBuffer buffer,
    IRunCancellation cancellation,
    ISettingsService settings,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<BuildRunExecutionService> logger) : IBuildRunExecutionService
{
    private const string CancelledStep = "Cancelled by a user.";
    private const string Stopped = "TimeOps stopped while the build was running. Start it again with Rebuild.";
    private const string Unexpected = "The build failed unexpectedly. See the Api log for details.";
    private const string ConnectionLost = "The connection to the Docker host was lost: ";
    private const string RecordFailed = "The build finished but its result could not be recorded. See the Api log for details.";
    private const string ContextOutside = "The context directory does not exist inside the source (a symbolic link may point out of it).";
    private const string DefaultPathTag = "latest";
    private const string ConnectedFormat = "Connected to {0}";
    private const string BuilderFormat = "Docker {0}, buildx {1}{2}";
    private const string ThroughSudo = " (through sudo -n)";
    private const string BuildingFormat = "Building {0} from {1} (Dockerfile {2}){3}";
    private const string NoCacheSuffix = ", no cache";
    private const string BuiltFormat = "Built {0}: {1} ({2:N0} bytes of context, {3:F1} s)";
    private const int ShortSha = 12;
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromMinutes(2);
    private const string KeepingFormat = "Keeping the {0} newest image(s) of {1} built by TimeOps; {2} older one(s) to remove";
    private const string NothingToCleanFormat = "{0} image(s) of {1} built by TimeOps: nothing to remove (keeping {2})";
    private const string RemovedFormat = "Removed {0}";
    private const string KeptInUseFormat = "Kept {0}: {1}";
    private const string InUseReason = "in use";
    private const string CleanupFailedFormat = "! Cleaning up old images failed (the build itself succeeded): {0}";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static string Format(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);

    private sealed class Outcome
    {
        public string? CommitSha { get; set; }
        public string? Tag { get; set; }
        public BuildResult? Result { get; set; }
    }

    public async Task ExecuteAsync(Guid runId, CancellationToken ct)
    {
        var run = await builds.FindForExecutionAsync(runId, ct);
        if (run is null || run.Status != RunStatus.Running) return;

        await using (var reporter = new BuildRunReporter(run, builds, events, buffer, options.Value, time, logger))
        {
            reporter.Start();
            await events.StatusAsync(run.Id, run.ToResponse());
            var outcome = new Outcome();
            RunStatus status;
            string? error;
            try
            {
                (status, error) = await RunAsync(run, reporter, outcome, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                (status, error) = cancellation.WasCancelledByUser(runId) ? (RunStatus.Cancelled, CancelledStep) : (RunStatus.Interrupted, Stopped);
            }
            catch (Exception failed) when (failed is BuildSourceException or BuildHostException or BuildException)
            {
                (status, error) = (RunStatus.Failed, failed.Message);
            }
            catch (Exception lost) when (lost is IOException or TimeoutException or OperationCanceledException)
            {
                (status, error) = (RunStatus.Failed, ConnectionLost + lost.Message);
            }
            catch (Exception unexpected)
            {
                logger.LogError(unexpected, "Build {RunId} failed unexpectedly", runId);
                (status, error) = (RunStatus.Failed, Unexpected);
            }

            await reporter.EndStepAsync(status == RunStatus.Succeeded ? StepStatuses.Ok : StepStatuses.Failed,
                status == RunStatus.Succeeded ? null : error, CancellationToken.None);
            await reporter.FinishAsync(status, status == RunStatus.Cancelled ? null : error, () => Record(run, outcome), RecordFailed);
        }
        buffer.Clear(run.Id);
    }

    private static void Record(BuildRun run, Outcome outcome)
    {
        if (outcome.CommitSha is { } sha) run.RecordCommit(sha);
        if (outcome.Tag is { } tag) run.RecordTag(tag);
        if (outcome.Result is { } result) run.RecordImage(result.ImageId, result.ContextBytes);
    }

    private async Task<(RunStatus, string?)> RunAsync(BuildRun run, BuildRunReporter reporter, Outcome outcome, CancellationToken ct)
    {
        await reporter.StepAsync(BuildRunSteps.FetchSource, ct);
        await using var checkout = await sources.CheckoutAsync(run.WorkspaceId, run.Source(), run.Id, reporter.Line, ct);
        outcome.CommitSha = checkout.CommitSha;
        outcome.Tag = run.ImageTag ?? (checkout.CommitSha is { } sha ? sha[..Math.Min(ShortSha, sha.Length)] : DefaultPathTag);
        var context = ContextDirectory(checkout.Directory, run.ContextPath);
        if (context is null) return (RunStatus.Failed, ContextOutside);

        await reporter.StepAsync(BuildRunSteps.Connect, ct);
        await using var session = await hosts.OpenAsync(run.WorkspaceId, run.DockerHostId, ct);
        reporter.Line(Format(ConnectedFormat, session.Description));
        var builder = new ImageBuilder(session.Shell);
        var versions = await builder.CheckAsync(ImageBuilder.DefaultCheckTimeout, ct);
        reporter.Line(Format(BuilderFormat, versions.DockerVersion, versions.BuildxVersion, versions.Sudo ? ThroughSudo : string.Empty));

        await reporter.StepAsync(BuildRunSteps.BuildImage, ct);
        var reference = run.ImageName + ':' + outcome.Tag;
        reporter.Line(Format(BuildingFormat, reference, run.ContextPath, run.DockerfilePath, run.NoCache ? NoCacheSuffix : string.Empty));
        var request = new BuildRequest(context, reference)
        {
            DockerfilePath = run.DockerfilePath,
            NoCache = run.NoCache,
            Timeout = TimeSpan.FromSeconds(run.TimeoutSeconds),
            Labels = BuildLabels.For(run, checkout.CommitSha),
        };
        var result = await builder.BuildAsync(request, line => reporter.Line(line.Text), ct);
        outcome.Result = result;
        reporter.Line(Format(BuiltFormat, reference, result.ImageId, result.ContextBytes, result.Duration.TotalSeconds));
        await CleanUpAsync(run, builder, reference, reporter, ct);
        return (RunStatus.Succeeded, null);
    }

    /// <summary>
    /// Removes the images of this image name TimeOps built in this workspace beyond the newest
    /// <see cref="BuildSettings.ImagesToKeep"/> (<see cref="BuildImageRetention"/>). A failure is logged and never fails
    /// the build: the image is built and loaded already.
    /// </summary>
    private async Task CleanUpAsync(BuildRun run, ImageBuilder builder, string reference, BuildRunReporter reporter, CancellationToken ct)
    {
        var keep = settings.GetBuilds().ImagesToKeep;
        if (keep <= 0) return;
        await reporter.StepAsync(BuildRunSteps.CleanUpImages, ct);
        try
        {
            var images = await builder.ListImagesAsync(new ImageQuery(run.ImageName, BuildImageRetention.Filters(run.WorkspaceId)), CleanupTimeout, ct);
            var built = (await builds.ListBuiltTagsAsync(run.WorkspaceId, run.DockerHostId, run.ImageName, ct))
                .Select(tag => run.ImageName + ':' + tag).ToHashSet(StringComparer.Ordinal);
            var remove = BuildImageRetention.ToRemove(images, built, keep, reference);
            if (remove.Count == 0)
            {
                reporter.Line(Format(NothingToCleanFormat, images.Count, run.ImageName, keep));
                return;
            }
            reporter.Line(Format(KeepingFormat, keep, run.ImageName, remove.Count));
            foreach (var removal in await builder.RemoveImagesAsync(remove, CleanupTimeout, ct))
                reporter.Line(removal.Removed ? Format(RemovedFormat, removal.Reference) : Format(KeptInUseFormat, removal.Reference, removal.Reason ?? InUseReason));
        }
        catch (Exception failed) when (failed is BuildException or IOException or TimeoutException)
        {
            reporter.Line(Format(CleanupFailedFormat, failed.Message));
        }
    }

    /// <summary>The context directory with links resolved, when it exists inside the (resolved) source root; otherwise null.</summary>
    internal static string? ContextDirectory(string sourceRoot, string contextPath)
    {
        try
        {
            var root = BuildSources.RealPath(sourceRoot);
            var context = BuildSources.RealPath(Path.Combine(root, contextPath));
            var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            if (context != root && !context.StartsWith(prefix, StringComparison.Ordinal)) return null;
            return Directory.Exists(context) ? context : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
