using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Application.Features.Outbox;
using TimeOps.Application.Features.Health;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Services;
using TimeOps.Kubernetes.Secrets;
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
    IVariableGroupRepository variableGroups,
    ISecretResolutionService resolution,
    IVariableResolutionService variableResolution,
    IAppHealthService health,
    IDockerRouteSync routeSync,
    IProxyRouteRenderer routes,
    DockerTemplateCatalog templates,
    IOutbox outbox,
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
    private static readonly TimeSpan HealthReportTimeout = TimeSpan.FromSeconds(10);
    private const string RecordFailed = "The run finished but its result could not be recorded. See the Api log for details.";
    private const string ErrorPrefix = "! ";
    private const string SecretsLineFormat = "Workspace secrets: {0}";
    private const string SecretStampFormat = "{0}:{1}";
    private const string SecretEntryFormat = "{0} (v{1}) from {2}";
    private const string GroupGone =
        "A variable group of this application no longer exists. Attach existing groups and save the application, then start a new run. Nothing was applied.";
    private const string GroupScopedFormat =
        "Variable group(s) {0} have scopes now: Docker applications can use only groups without scopes. Attach other groups, then start a new run. Nothing was applied.";
    private const string TemplateValuesUnreadable =
        "The stored secret inputs of this run cannot be decrypted (the encryption keys of this installation changed). Enter them again with Edit settings, then start a new run. Nothing was applied.";
    private const string InputCarriageReturnFormat =
        "Template input `{0}` holds a carriage return, which a Docker env file cannot carry. Change it with Edit settings, then start a new run. Nothing was applied.";
    private const string MissingFormat = "Secret(s) {0} no longer exist in the application's variable groups. Nothing was applied.";
    private const string UnreadableFormat =
        "Secret `{0}` could not be decrypted (the encryption keys of this installation changed). Set its value again on the Secrets page, then start a new run.";
    private const string CarriageReturnFormat =
        "Secret `{0}` holds a carriage return, which a Docker env file cannot carry. Change its value, then start a new run. Nothing was applied.";
    private const string VariablesLineFormat = "Workspace variables: {0}";
    private const string VariableEntryFormat = "{0} from {1}";
    private const string VariableMissingFormat = "Variable(s) {0} no longer exist in the application's variable groups. Nothing was applied.";
    private const string ConnectedFormat = "Connected to {0} ({1}) as {2}";
    private const string VersionsFormat = "Docker {0}, Compose {1}{2}";
    private const string ThroughSudo = " (through sudo -n)";
    private const string ServicesFormat = "Services: {0}";
    private const string ImagesFormat = "Images: {0}";
    private const string ProjectFreeFormat = "Project '{0}' is free or already managed by TimeOps.";
    private const string WrittenFormat = "~/{0}/{1}/{2} written (mode 600)";
    private const string ProxyFileWrittenFormat = "~/{0}/{1}/dynamic/{2} written (mode 600)";
    private const string KeptLine = "Volumes and the project directory were kept.";
    private const string ContainerFormat = "{0}: {1}{2}, {3}, {4}";
    private const string HealthFormat = " ({0})";
    private const string NoContainersLine = "No containers.";
    private const string ListSeparator = ", ";
    private const string ChangeFormat = "{0,-9} {1} {2}";
    private const string NoChangesLine = "Nothing to change.";
    private const string NothingToJoinFormat =
        "Service '{0}' has no container after start, so it could not join {1}: other applications cannot reach it.";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static string Format(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);

    private sealed class Outcome
    {
        public IReadOnlyList<ContainerInfo>? Containers { get; set; }

        /// <summary>Inspect details of <see cref="Containers"/>, by name (best effort; empty when unreadable).</summary>
        public IReadOnlyDictionary<string, ContainerDetails>? Details { get; set; }

        /// <summary>What <c>compose up --dry-run</c> reported (plan and apply).</summary>
        public IReadOnlyList<PlannedChange>? Changes { get; set; }

        /// <summary>name → group and version of every secret the run resolved (JSON, recorded on the run).</summary>
        public string? SecretVersions { get; set; }

        /// <summary>name → group and value of every variable the run resolved (JSON, recorded on the run).</summary>
        public string? VariableValues { get; set; }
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
                (status, error) = app is null ? (RunStatus.Failed, AppGone) : await RunAsync(run, app, reporter, outcome, ct);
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
            await WakeRoutesAsync(run, app, status);
            // The run read the containers at its end: the same health record as a Refresh (the list stays current).
            if (app is not null && outcome.Containers is { } read)
            {
                using var timeout = new CancellationTokenSource(HealthReportTimeout);
                try
                {
                    await health.ReportAsync(DockerAppHealth.FromContainers(app.WorkspaceId, app.Id, app.DockerHostId, app.Deployed, read), timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    // Too slow to record: the next check records it.
                }
            }
        }
        buffer.Clear(run.Id);
    }

    private void Record(DockerAppRun run, DockerApp? app, Outcome outcome, RunStatus status)
    {
        if (outcome.Changes is { } changes) run.RecordChanges(DockerMappings.WriteChanges(changes));
        if (outcome.SecretVersions is { } versions) run.RecordSecrets(versions);
        if (outcome.VariableValues is { } variables) run.RecordVariables(variables);
        if (outcome.Containers is { } containers)
        {
            var json = DockerMappings.WriteContainers(containers, outcome.Details);
            run.RecordContainers(json);
            app?.RecordContainers(json, Now);
        }
        if (app is null || status != RunStatus.Succeeded) return;
        switch (run.Mode)
        {
            case DockerAppRunMode.Apply:
                var revision = app.Revision + 1;
                app.RecordApply(revision, run.ConfigVersion, Now);
                run.RecordRevision(revision);
                break;
            case DockerAppRunMode.Uninstall:
                app.RecordUninstall();
                break;
        }
    }

    /// <summary>
    /// After a successful apply or uninstall, apart from the run's own record (a domain saved during the run must not fail
    /// it): an apply puts the application's domains back to pending (an `up` may recreate containers and networks), an
    /// uninstall makes them inactive, and any proxy change puts every domain of the host back to pending (a new proxy
    /// container joined no network). Then a route sync of the host is published to the outbox. Never fails the run.
    /// </summary>
    private async Task WakeRoutesAsync(DockerAppRun run, DockerApp? app, RunStatus status)
    {
        if (app is null || status != RunStatus.Succeeded || run.Mode == DockerAppRunMode.Plan) return;
        try
        {
            if (app.Role == DockerAppRole.Proxy) await apps.MarkHostDomainsPendingAsync(app.WorkspaceId, app.DockerHostId, CancellationToken.None);
            // Uninstall too: the route sync (holding the host's lease) records them inactive and removes a route file an
            // earlier, still running sync may have written after the run's own cleanup.
            else await apps.MarkAppDomainsAsync(app.WorkspaceId, app.Id, DomainRouteStatus.Pending, CancellationToken.None);
            await outbox.PublishAsync(app.WorkspaceId, OutboxMessageTypes.DockerRouteSync, app.DockerHostId, CancellationToken.None);
        }
        catch (Exception error)
        {
            // The sweep (DockerRouteSyncWorker) still finds the pending domains.
            logger.LogWarning(error, "Marking the domains of Docker host {HostId} pending failed after run {RunId}", app.DockerHostId, run.Id);
        }
    }

    private async Task<(RunStatus, string?)> RunAsync(DockerAppRun run, DockerApp app, DockerAppRunReporter reporter, Outcome outcome, CancellationToken ct)
    {
        await reporter.StepAsync(DockerAppRunSteps.Connect, ct);
        var host = await hosts.FindAsync(run.WorkspaceId, run.DockerHostId, ct);
        if (host is null) return (RunStatus.Failed, HostGone);
        string? compose = null;
        string? envFile = null;
        if (run.Mode != DockerAppRunMode.Uninstall)
        {
            // Decrypted in memory for the script only; never logged.
            var source = secrets.RevealCompose(run.WorkspaceId, run.ComposeCiphertext);
            if (source is null) return (RunStatus.Failed, ComposeUnreadable);
            // Before connecting: a deleted variable, or a deleted or unreadable secret, fails the run without touching the host.
            var names = DockerSecrets.Collect(source);
            var variableNames = DockerSecrets.CollectVariables(source);
            var (resolved, error) = await ResolveAsync(run, names, variableNames, ct);
            if (resolved is null) return (RunStatus.Failed, error);
            // A template application's secret inputs stored on it (typed or generated): decrypted for the env file only.
            var inputs = secrets.RevealTemplateValues(run.WorkspaceId, run.TemplateValuesCiphertext);
            if (inputs is null) return (RunStatus.Failed, TemplateValuesUnreadable);
            if (inputs.FirstOrDefault(i => !ComposeEnvFile.CanHold(i.Value)).Key is { } badInput)
                return (RunStatus.Failed, Format(InputCarriageReturnFormat, badInput));
            reporter.Mask = new ValueMask([.. resolved.Values.Values, .. inputs.Values]);
            if (resolved.Versions.Count > 0)
            {
                outcome.SecretVersions = SecretVersions.Write(resolved.Versions);
                reporter.Line(Format(SecretsLineFormat, string.Join(ListSeparator, resolved.Versions.OrderBy(v => v.Key, StringComparer.Ordinal)
                    .Select(v => Format(SecretEntryFormat, v.Key, v.Value.Version, resolved.GroupNames.GetValueOrDefault(v.Value.GroupId) ?? "")))));
            }
            if (resolved.Variables.Count > 0)
            {
                outcome.VariableValues = VariableValues.Write(resolved.Variables);
                reporter.Line(Format(VariablesLineFormat, string.Join(ListSeparator, resolved.Variables.OrderBy(v => v.Key, StringComparer.Ordinal)
                    .Select(v => Format(VariableEntryFormat, v.Key, resolved.GroupNames.GetValueOrDefault(v.Value.GroupId) ?? "")))));
            }
            compose = DockerConfigRollout.Stamp(DockerSecrets.HostCompose(source, names, variableNames), resolved.Stamps);
            envFile = DockerSecrets.EnvFile(resolved.Values, inputs, resolved.Variables.ToDictionary(v => v.Key, v => v.Value.Value, StringComparer.Ordinal));
        }

        await using var session = await sessions.OpenAsync(host, ct);
        reporter.Line(Format(ConnectedFormat, session.Server.Name, session.Server.Host, session.Server.Username));
        var client = session.Client;
        var project = new ComposeProject(run.ComposeProject);
        void Log(string line, bool isError) => reporter.Line(isError ? ErrorPrefix + line : line);

        await reporter.StepAsync(DockerAppRunSteps.CheckDocker, ct);
        var versions = await client.CheckAsync(ct);
        reporter.Line(Format(VersionsFormat, versions.DockerVersion, versions.ComposeVersion, versions.UsesSudo ? ThroughSudo : ""));
        // Plan too: a compose declaring the shared network as external fails its dry run without it. Logs only a creation.
        if (run.Mode != DockerAppRunMode.Uninstall) await DockerSharedNetwork.EnsureAsync(client, reporter.Line, ct);

        var longTimeout = TimeSpan.FromSeconds(run.TimeoutSeconds) + options.Value.DefaultStepTimeout;
        switch (run.Mode)
        {
            case DockerAppRunMode.Plan:
                await reporter.StepAsync(DockerAppRunSteps.Validate, ct);
                var plan = await client.ValidateAsync(project, compose!, envFile, Log, ct);
                reporter.Line(Format(ServicesFormat, string.Join(ListSeparator, plan.Services)));
                reporter.Line(Format(ImagesFormat, string.Join(ListSeparator, plan.Images)));
                await client.EnsureOwnedAsync(project, ct);
                reporter.Line(Format(ProjectFreeFormat, project.Name));
                await PlanChangesAsync(client, project, compose!, envFile, reporter, outcome, ct);
                break;

            case DockerAppRunMode.Apply:
                await reporter.StepAsync(DockerAppRunSteps.Validate, ct);
                await client.ValidateAsync(project, compose!, envFile, Log, ct);
                await client.EnsureOwnedAsync(project, ct);
                await PlanChangesAsync(client, project, compose!, envFile, reporter, outcome, ct);
                await reporter.StepAsync(DockerAppRunSteps.Write, ct);
                await client.WriteAsync(project, compose!, envFile, ct);
                reporter.Line(Format(WrittenFormat, ComposeProject.BaseDirectory, project.Name, ComposeProject.ComposeFileName));
                if (app.Role == DockerAppRole.Proxy)
                {
                    // dynamic/ must belong to the login user before compose bind-mounts it (a missing source becomes root's
                    // and the route sync could only take it back with sudo). Install does this first; a proxy applied
                    // again (a reinstalled host, the proxy dialog's Apply) gets it here.
                    await client.WriteProxyFileAsync(project, DockerProxy.SharedFile, routes.RenderShared(), ct);
                    reporter.Line(Format(ProxyFileWrittenFormat, ComposeProject.BaseDirectory, project.Name, DockerProxy.SharedFile));
                }
                await reporter.StepAsync(DockerAppRunSteps.Pull, ct);
                await client.PullAsync(project, longTimeout, Log, ct);
                await reporter.StepAsync(DockerAppRunSteps.Up, ct);
                try
                {
                    await client.UpAsync(project, run.TimeoutSeconds, Log, ct);
                }
                catch (DockerCommandException)
                {
                    // A failed up (a container unhealthy) may leave the others running: record them, so the application
                    // shows them and can be uninstalled although it never became deployed.
                    outcome.Containers = await TryPsAsync(client, project, ct);
                    if (outcome.Containers is { } left) outcome.Details = await DockerContainerDetailsReader.ReadAsync(client, left, logger, ct);
                    throw;
                }
                // Template databases, and template tools with a web interface (they reach the databases), join the shared
                // network under the application's name (never their service name).
                if (app.Template is { } templateName && templates.Find(templateName)?.SharedNetworkService is { } shared)
                {
                    await reporter.StepAsync(DockerAppRunSteps.JoinNetwork, ct);
                    var started = await client.PsAsync(project, ct);
                    if (!await DockerSharedNetwork.JoinAsync(client, started, shared, run.AppName, reporter.Line, ct))
                        return (RunStatus.Failed, Format(NothingToJoinFormat, shared, DockerNetworks.Shared));
                }
                break;

            case DockerAppRunMode.Uninstall:
                await client.EnsureOwnedAsync(project, ct);
                await reporter.StepAsync(DockerAppRunSteps.Down, ct);
                // Best effort, logged: the proxy stops routing here and leaves the networks `down` removes.
                if (app.Domains.Count > 0) await routeSync.CleanupAppAsync(app, client, reporter.Line, ct);
                await client.DownAsync(project, longTimeout, Log, ct);
                reporter.Line(KeptLine);
                break;
        }

        await reporter.StepAsync(DockerAppRunSteps.Status, ct);
        var containers = await client.PsAsync(project, ct);
        outcome.Containers = containers;
        outcome.Details = await DockerContainerDetailsReader.ReadAsync(client, containers, logger, ct);
        foreach (var c in containers)
            reporter.Line(Format(ContainerFormat, c.Service, c.State, c.Health.Length > 0 ? Format(HealthFormat, c.Health) : "", c.Image, c.Status));
        if (containers.Count == 0) reporter.Line(NoContainersLine);
        return (RunStatus.Succeeded, null);
    }

    /// <summary>The project's containers, or null when they cannot be read (best effort after a failure).</summary>
    private static async Task<IReadOnlyList<ContainerInfo>?> TryPsAsync(DockerClient client, ComposeProject project, CancellationToken ct)
    {
        try
        {
            return await client.PsAsync(project, ct);
        }
        catch (Exception error) when (error is DockerCommandException or IOException or TimeoutException)
        {
            return null;
        }
    }

    /// <summary>The "Plan changes" step: <c>compose up --dry-run</c>, one log line per change (compose's own lines are not logged).</summary>
    private static async Task PlanChangesAsync(DockerClient client, ComposeProject project, string compose, string? envFile, DockerAppRunReporter reporter,
        Outcome outcome, CancellationToken ct)
    {
        await reporter.StepAsync(DockerAppRunSteps.Plan, ct);
        var changes = await client.DryRunAsync(project, compose, envFile, (_, _) => { }, ct);
        outcome.Changes = changes;
        foreach (var change in changes)
            reporter.Line(Format(ChangeFormat, change.Action.ToString().ToLowerInvariant(), change.Kind.ToString().ToLowerInvariant(), change.Name));
        if (changes.Count == 0) reporter.Line(NoChangesLine);
    }

    /// <summary>
    /// Workspace secrets the run uses: name → value (in memory only), name → group and version; workspace variables: name →
    /// group and value; group names; compose variable → what its rollout checksum follows (<see cref="DockerConfigRollout"/>).
    /// </summary>
    private sealed record Resolved(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, AppliedSecret> Versions,
        IReadOnlyDictionary<string, AppliedVariable> Variables, IReadOnlyDictionary<Guid, string> GroupNames, IReadOnlyDictionary<string, string> Stamps);

    /// <summary>
    /// Values of the secrets <paramref name="names"/> and of <paramref name="variables"/> from the run's snapshot groups, checked again (a group may have
    /// been deleted or scoped since the save); an error when a group or a name is missing, a value unreadable or not
    /// writable to an env file.
    /// </summary>
    private async Task<(Resolved?, string?)> ResolveAsync(DockerAppRun run, IReadOnlyList<string> names, IReadOnlyList<string> variables,
        CancellationToken ct)
    {
        if (names.Count + variables.Count == 0)
            return (new Resolved(new Dictionary<string, string>(), new Dictionary<string, AppliedSecret>(), new Dictionary<string, AppliedVariable>(),
                new Dictionary<Guid, string>(), new Dictionary<string, string>()), null);
        var groupIds = run.VariableGroupIds();
        var groups = await variableGroups.ListByIdsAsync(run.WorkspaceId, groupIds, ct);
        if (groupIds.Count != groups.Count) return (null, GroupGone);
        var scoped = groups.Where(g => g.Scopes.Count > 0).Select(g => $"`{g.Name}`").ToList();
        if (scoped.Count > 0) return (null, Format(GroupScopedFormat, string.Join(ListSeparator, scoped)));

        var lookup = await resolution.ResolveAsync(run.WorkspaceId, groupIds, names, ct);
        if (lookup.Missing.Count > 0) return (null, Format(MissingFormat, string.Join(ListSeparator, lookup.Missing.Select(m => $"`{m}`"))));
        var variableLookup = await variableResolution.ResolveAsync(run.WorkspaceId, groupIds, variables, ct);
        if (variableLookup.Missing.Count > 0)
            return (null, Format(VariableMissingFormat, string.Join(ListSeparator, variableLookup.Missing.Select(m => $"`{m}`"))));
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var secret in lookup.Found.Values)
        {
            try
            {
                values[secret.Name] = secrets.Decrypt(secret.ValueCiphertext, new SecretScope(run.WorkspaceId, SecretPurposes.WorkspaceSecret));
            }
            catch (Exception)
            {
                // The exception says nothing useful to a user and could name internals.
                return (null, Format(UnreadableFormat, secret.Name));
            }
            if (!ComposeEnvFile.CanHold(values[secret.Name])) return (null, Format(CarriageReturnFormat, secret.Name));
        }
        // A secret's id and version, never its value: a secret created again with the same name starts at version 1 with another id.
        var stamps = lookup.Found.Values.Select(s => KeyValuePair.Create(ComposeEnvFile.Variable(s.Name), Format(SecretStampFormat, s.Id, s.Version)))
            .Concat(variableLookup.Found.Values.Select(v => KeyValuePair.Create(ComposeEnvFile.WorkspaceVariable(v.Name), v.Value)))
            .ToDictionary(StringComparer.Ordinal);
        return (new Resolved(values, lookup.AppliedAll(), variableLookup.AppliedAll(), groups.ToDictionary(g => g.Id, g => g.Name), stamps), null);
    }
}
