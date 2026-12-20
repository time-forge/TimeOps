using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.SourceRepositories;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Rendering;
using TimeOps.Kubernetes.Secrets;
using TimeOps.Sources;
using App = TimeOps.Domains.Entities.App;

namespace TimeOps.Infra.Services.Apps;

/// <summary>
/// Executes one claimed application run: Connect (SSH tunnel) → Render (helm / YAML) → Plan (dry run) → Apply → Wait for
/// health → Prune; uninstall: Connect → Delete → Wait for deletion. Runs the run's snapshot, never the application's
/// current source. Values reach only the renderer; logs, step messages and objects hold names and paths only.
/// Workspace secrets referenced by the snapshot are resolved before connecting (current values, never stored), substituted
/// into the values (before helm) or the YAML's Secret <c>stringData</c> (after parsing), delivered in the managed Secret,
/// stamped on the workloads that read them (<see cref="RolloutStamp"/>) and masked in everything the run records. References
/// only the render shows (a chart's own values or templates, in a Secret) are resolved after rendering, the same way.
/// Workspace variables follow the same path, but may stand in any string value, are not masked, and their values are
/// recorded on the run.
/// </summary>
public sealed class AppRunExecutionService(
    IAppRepository apps,
    IClusterRepository clusters,
    IVariableGroupRepository variableGroups,
    ISecretResolutionService resolution,
    IVariableResolutionService variableResolution,
    IClusterConnector connector,
    IManifestRenderer renderer,
    IManifestApplier applier,
    IRunEvents events,
    IRunLogBuffer buffer,
    IRunCancellation cancellation,
    ISecretProtector secrets,
    ISourceRepositoryRepository sourceRepositories,
    ICredentialRepository credentialStore,
    ISourceFetcher sourceFetcher,
    IOptions<SourcesOptions> sourcesOptions,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<AppRunExecutionService> logger) : IAppRunExecutionService
{
    private const string AppGone = "The application was deleted before the run started.";
    private const string ClusterGone = "The cluster no longer exists.";
    private const string HooksInstallLine = "Chart hooks: install (pre-install, post-install), the first apply";
    private const string HooksUpgradeLine = "Chart hooks: upgrade (pre-upgrade, post-upgrade)";
    private const string RepositoryGone = "The application's Git repository was deleted. Choose another repository.";
    private const string GitSourceMissing = "The application has no Git repository. Edit the application.";
    private const string AuthenticationHint =
        "The repository's token was refused, or it cannot see this repository: edit it in Delivery → Repositories. ";
    private const string TokenUnreadable =
        "The repository's credential cannot be decrypted (the encryption keys changed): enter its secret again in Credentials.";
    private const string CredentialGone = "The repository's credential was deleted. Choose another one in Delivery → Repositories.";
    private const int ShortShaLength = 7;
    private const string RootPath = "/";
    private const string CancelledStep = "Cancelled by a user.";
    private const string Stopped = "TimeOps stopped while the run was executing. Check the cluster, then start the run again.";
    private const string Unexpected = "The run failed unexpectedly. See the Api log for details.";
    private const char BuildMetadata = '+';
    private const string ConnectionLost = "The connection to the cluster was lost: ";
    private const string SourceUnreadable =
        "The application's YAML or values could not be decrypted (the encryption keys of this installation changed). Paste the source again on the application, then start a new run.";
    private const string ManagedSecretType = "Opaque";
    private const string ApiVersionField = "apiVersion";
    private const string KindField = "kind";
    private const string SecretTypeField = "type";
    private const string StringDataField = "stringData";
    private const int MaxListedPaths = 5;
    /// <summary>Apply runs read for the earlier values of a variable.</summary>
    private const int EarlierAppliesRead = 5;
    private const string TooManySecrets =
        "The rendered manifests reference more workspace secrets than one application may use. Nothing was applied.";
    private const string TooManyVariables =
        "The rendered manifests reference more workspace variables than one application may use. Nothing was applied.";
    private const string RecordFailed = "The run finished but its result could not be recorded. See the Api log for details.";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>What the run produced, applied to the run and the application when it finishes.</summary>
    private sealed class Outcome
    {
        public IReadOnlyList<ObjectResult>? Objects { get; set; }
        public IReadOnlyList<InventoryItem>? Inventory { get; set; }
        public int? Revision { get; set; }
        public string? SecretVersions { get; set; }
        /// <summary>Names only the render referenced (recorded on the application by a successful apply).</summary>
        public IReadOnlyList<string> RenderedSecretRefs { get; set; } = [];
        public string? VariableValues { get; set; }
        /// <summary>As <see cref="RenderedSecretRefs"/>, for variables.</summary>
        public IReadOnlyList<string> RenderedVariableRefs { get; set; } = [];
        public IReadOnlyList<string> Warnings { get; set; } = [];
        /// <summary>Git source: the commit Fetch source checked out (recorded even when a later step fails).</summary>
        public (string Sha, string? Ref, string? Subject)? Commit { get; set; }
    }

    /// <summary>A fetched Git source: the snapshot (deleted when the run ends) and what it holds.</summary>
    private sealed record GitFetch(SourceSnapshot Snapshot, GitSourceContent Content);

    /// <summary>
    /// Workspace secrets the run uses: name → value (in memory only) and name → group and version (recorded); workspace
    /// variables: name → group and value (recorded); and the group names (log lines).
    /// </summary>
    private sealed record Resolved(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, AppliedSecret> Versions,
        IReadOnlyDictionary<string, AppliedVariable> Variables, IReadOnlyDictionary<Guid, string> GroupNames)
    {
        public static readonly Resolved None = new(new Dictionary<string, string>(), new Dictionary<string, AppliedSecret>(),
            new Dictionary<string, AppliedVariable>(), new Dictionary<Guid, string>());

        /// <summary>Variable name → value, for substitution.</summary>
        public IReadOnlyDictionary<string, string> VariableTexts { get; } = Variables.ToDictionary(v => v.Key, v => v.Value.Value, StringComparer.Ordinal);

        public Resolved With(Resolved more) => new(
            Values.Concat(more.Values).ToDictionary(StringComparer.Ordinal),
            Versions.Concat(more.Versions).ToDictionary(StringComparer.Ordinal),
            Variables.Concat(more.Variables).ToDictionary(StringComparer.Ordinal),
            GroupNames.Concat(more.GroupNames).DistinctBy(g => g.Key).ToDictionary());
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
                // The exception text may quote a resolved secret (e.g. a parser echoing input): masked like the run's own text.
                logger.LogError("Application run {RunId} failed unexpectedly: {Error}", runId, reporter.Mask.Mask(unexpected.ToString()));
                (status, error) = (RunStatus.Failed, Unexpected);
            }

            if (status != RunStatus.Succeeded) await reporter.EndStepAsync(StepStatuses.Failed, error, CancellationToken.None);
            else await reporter.EndStepAsync(StepStatuses.Ok, null, CancellationToken.None);
            await reporter.FinishAsync(status, status == RunStatus.Cancelled ? null : error, () => Record(run, app, outcome, status, reporter.Mask),
                RecordFailed);
        }
        buffer.Clear(run.Id);
    }

    private void Record(AppRun run, App? app, Outcome outcome, RunStatus status, ValueMask mask)
    {
        if (outcome.SecretVersions is { } versions) run.RecordSecrets(versions);
        if (outcome.VariableValues is { } variables) run.RecordVariables(variables);
        if (outcome.Commit is { } commit) run.RecordCommit(commit.Sha, commit.Ref, commit.Subject);
        if (outcome.Warnings.Count > 0) run.RecordWarnings(AppRunRecords.WriteWarnings(outcome.Warnings));
        if (outcome.Objects?.Select(o => o with { Message = mask.Mask(o.Message) }).ToList() is { } objects)
            run.RecordObjects(AppRunRecords.WriteObjects(objects), AppRunRecords.Count(objects, status == RunStatus.Failed));
        if (app is null || outcome.Inventory is not { } inventory) return;
        var json = AppRunRecords.WriteInventory(inventory);
        if (outcome.Revision is { } revision)
        {
            app.RecordApply(revision, json, inventory.Count, Now);
            app.RecordRenderedSecretRefs(outcome.RenderedSecretRefs);
            app.RecordRenderedVariableRefs(outcome.RenderedVariableRefs);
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

        // Before connecting: a deleted variable, or a deleted or unreadable secret, fails the run without touching the cluster.
        var source = new AppSourceText(null, null);
        var resolved = Resolved.None;
        if (run.Mode != AppRunMode.Uninstall)
        {
            // Decrypted in memory for the renderer only; the rendered manifests are never stored.
            source = secrets.Reveal(run.WorkspaceId, run.YamlCiphertext, run.ValuesCiphertext);
            if (source.Unreadable) return (RunStatus.Failed, SourceUnreadable);
            var (found, resolveError) = await ResolveAsync(run, app.EnvironmentId, source, ct);
            if (found is null) return (RunStatus.Failed, resolveError);
            resolved = found;
            reporter.Mask = new ValueMask(resolved.Values.Values);
            outcome.SecretVersions = SecretVersions.Write(resolved.Versions);
            outcome.VariableValues = VariableValues.Write(resolved.Variables);
            if (resolved.Versions.Count > 0) reporter.Line($"Workspace secrets: {Describe(resolved)}");
            if (resolved.Variables.Count > 0) reporter.Line($"Workspace variables: {DescribeVariables(resolved)}");
        }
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

            var previous = AppRunRecords.ReadInventory(app.InventoryJson);
            // Helm's install vs upgrade, for chart hooks: an upgrade once an apply succeeded and its objects are still
            // there (a failed first apply is retried as an install; an uninstall starts over).
            var applyOptions = new ApplyOptions(app.Id, app.Revision + 1, run.Namespace, app.AdoptExisting, app.OverwriteSecrets,
                TimeSpan.FromSeconds(app.TimeoutSeconds), Upgrade: app.Revision > 0 && previous.Count > 0);

            if (run.Mode == AppRunMode.Uninstall)
            {
                var removed = await Guard(() => applier.UninstallAsync(session, previous, applyOptions, reporter, ct), outcome);
                outcome.Objects = removed.Results;
                outcome.Inventory = removed.Inventory;
                return removed.Succeeded ? (RunStatus.Succeeded, null) : (RunStatus.Failed, removed.Error);
            }

            GitFetch? git = null;
            if (run.SourceType == AppSourceType.Git)
            {
                await reporter.StepAsync(AppRunSteps.FetchSource, ct);
                var (fetched, fetchError) = await FetchAsync(run, reporter, outcome, ct);
                if (fetched is null) return (RunStatus.Failed, fetchError);
                git = fetched;
            }
            // The snapshot is deleted whatever happens next (success, failure, cancellation).
            await using var snapshot = new SnapshotLease(this, git?.Snapshot, run.Id);

            await reporter.StepAsync(AppRunSteps.Render, ct);
            RenderResult rendered;
            try
            {
                // Escapes kept: the pass over the render resolves only what the chart itself references.
                var values = source.ValuesYaml is null
                    ? null
                    : SecretPlaceholders.SubstituteValues(source.ValuesYaml, resolved.Values, keepEscaped: true, resolved.VariableTexts);
                var kube = kubeVersion.Split(BuildMetadata)[0];
                var request = git switch
                {
                    { Content.Kind: GitSourceKind.HelmChart } => new RenderRequest(ChartSourceType.LocalChart, run.AppName, run.Namespace, null,
                        git.Snapshot.RootPath, null, values, null, kube, [.. resolved.Values.Values], git.Content.ValueFiles),
                    { Content.Kind: GitSourceKind.YamlDirectory } => new RenderRequest(ChartSourceType.Yaml, run.AppName, run.Namespace, null, null,
                        null, null, git.Content.Yaml, kube, [.. resolved.Values.Values]),
                    _ => new RenderRequest(ToSource(run.SourceType), run.AppName, run.Namespace, run.RepoUrl, ChartReference(run), run.Version, values,
                        source.Yaml, kube, [.. resolved.Values.Values]),
                };
                if (git?.Content.Kind == GitSourceKind.YamlDirectory && values is not null)
                    reporter.Line("Warning: the application's values are ignored: the path holds plain YAML manifests, not a Helm chart.");
                rendered = await renderer.RenderAsync(request, ct);
            }
            catch (Exception error) when (error is RenderException or SecretPlaceholderException)
            {
                return (RunStatus.Failed, error.Message);
            }

            // References the source did not show (a chart's own values or templates): secrets only inside a Secret, variables in
            // any value but the object's identity; resolved like the source's (groups and scopes checked again), before
            // anything is planned or applied.
            var scan = SecretPlaceholders.ScanRendered(rendered.Manifests);
            if (scan.Misplaced.Count > 0) return (RunStatus.Failed, Misplaced(scan.Misplaced));
            if (scan.MisplacedVariables.Count > 0) return (RunStatus.Failed, MisplacedVariables(scan.MisplacedVariables));
            var newSecrets = scan.Names.Where(n => !resolved.Values.ContainsKey(n)).ToList();
            var newVariables = scan.Variables.Where(n => !resolved.Variables.ContainsKey(n)).ToList();
            if (newSecrets.Count + newVariables.Count > 0)
            {
                if (!App.FitsSecretNames([.. resolved.Values.Keys, .. newSecrets])) return (RunStatus.Failed, TooManySecrets);
                if (!App.FitsSecretNames([.. resolved.Variables.Keys, .. newVariables])) return (RunStatus.Failed, TooManyVariables);
                var (more, moreError) = await ResolveNamesAsync(run, app.EnvironmentId, newSecrets, newVariables, fromRender: true, ct);
                if (more is null) return (RunStatus.Failed, moreError);
                if (more.Versions.Count > 0) reporter.Line($"Workspace secrets referenced by the rendered manifests: {Describe(more)}");
                if (more.Variables.Count > 0) reporter.Line($"Workspace variables referenced by the rendered manifests: {DescribeVariables(more)}");
                resolved = resolved.With(more);
                reporter.Mask = new ValueMask(resolved.Values.Values);
                outcome.SecretVersions = SecretVersions.Write(resolved.Versions);
                outcome.VariableValues = VariableValues.Write(resolved.Variables);
            }
            // Every name the render holds, also those the source holds too: removing them from the source keeps them in use.
            outcome.RenderedSecretRefs = [.. scan.Names];
            outcome.RenderedVariableRefs = [.. scan.Variables];
            IReadOnlyList<Manifest> manifests;
            try
            {
                manifests = SecretPlaceholders.SubstituteManifests(rendered.Manifests, resolved.Values, resolved.VariableTexts);
            }
            catch (SecretPlaceholderException error)
            {
                return (RunStatus.Failed, error.Message);
            }
            if (run.ManagedSecretName is { } managedName && run.ManagedSecretKeys() is { Count: > 0 } managedKeys)
            {
                if (manifests.Any(m => m.Kind == KnownKinds.Secret && m.Group == KnownKinds.CoreGroup && m.Name == managedName))
                    return (RunStatus.Failed,
                        $"The render already contains a Secret named {managedName}. Choose another name for the managed Secret. Nothing was applied.");
                manifests = [.. manifests, ManagedSecret(managedName, run.Namespace, managedKeys, resolved.Values)];
            }
            manifests = RolloutStamp.Apply(manifests, [.. resolved.Values.Values], run.Namespace);
            manifests = RolloutStamp.ApplyVariables(manifests, [.. resolved.VariableTexts.Values], run.Namespace);
            outcome.Warnings = LeakScanner.Find(manifests, resolved.Values)
                .Select(leak => $"Secret {leak.SecretName} appears in {leak.Object}: anyone who can read that object sees it. Reference it from a Secret instead.")
                .ToList();
            foreach (var warning in outcome.Warnings) reporter.Line("Warning: " + warning);

            var tracked = previous.Concat(manifests.Where(m => m.Hook is null)
                    .Select(m => new InventoryItem(m.ApiVersion, m.Kind, m.Namespace ?? run.Namespace, m.Name)))
                .DistinctBy(i => i.Key, StringComparer.Ordinal).ToList();
            if (!AppRunRecords.FitsInventory(tracked))
                return (RunStatus.Failed, $"The render has too many objects ({manifests.Count}) for TimeOps to track. Nothing was applied.");
            reporter.Line(rendered.HelmVersion is null
                ? $"Rendered {manifests.Count} objects"
                : $"Rendered {manifests.Count} objects (helm {rendered.HelmVersion})");
            if (manifests.Any(m => m.Hook is not null))
                reporter.Line(applyOptions.Upgrade ? HooksUpgradeLine : HooksInstallLine);
            applyOptions = applyOptions with
            {
                StoreValues = [.. resolved.Values.Values],
                Variables = await VariableMergeAsync(run, resolved, generated: rendered.HelmVersion is not null, ct),
            };

            await reporter.StepAsync(AppRunSteps.Plan, ct);
            var plan = await applier.PlanAsync(session, manifests, previous, applyOptions, reporter, ct);
            outcome.Objects = plan.Results;
            if (!plan.Succeeded) return (RunStatus.Failed, plan.Error);
            if (run.Mode == AppRunMode.Plan) return (RunStatus.Succeeded, null);
            // The plan already knows: an apply must not write the objects ordered before a conflict.
            if (plan.Results.Any(r => r.Action == ObjectAction.Conflict)) return (RunStatus.Failed, await DescribeConflictsAsync(run.WorkspaceId, plan.Results, ct));

            var applied = await Guard(() => applier.ApplyAsync(session, manifests, previous, applyOptions, reporter, ct), outcome);
            outcome.Objects = applied.Results;
            outcome.Inventory = applied.Inventory;
            if (!applied.Succeeded) return (RunStatus.Failed, applied.Error);
            outcome.Revision = applyOptions.Revision;
            return (RunStatus.Succeeded, null);
        }
    }

    /// <summary>
    /// The run's variables with the values recent applies used, failed ones too: one that stopped halfway may have written
    /// its values into a Secret.
    /// </summary>
    private async Task<VariableMerge?> VariableMergeAsync(AppRun run, Resolved resolved, bool generated, CancellationToken ct)
    {
        if (resolved.Variables.Count == 0) return null;
        var earlier = (await apps.ListRecentVariableValuesAsync(run.WorkspaceId, run.AppId, run.Id, EarlierAppliesRead, ct)).Select(VariableValues.Read).ToList();
        return new VariableMerge([.. resolved.VariableTexts.Select(v => new VariableSpelling(v.Value,
            [.. earlier.Where(e => e.ContainsKey(v.Key)).Select(e => e[v.Key].Value).Distinct(StringComparer.Ordinal)]))], generated);
    }

    /// <summary>Current values of the secrets and variables the snapshot references; an error when one is missing or unreadable.</summary>
    private async Task<(Resolved?, string?)> ResolveAsync(AppRun run, Guid? environmentId, AppSourceText source, CancellationToken ct)
    {
        IReadOnlyList<string> names, variables;
        try
        {
            variables = VariableReferences.Collect(run.SourceType, source.Yaml, source.ValuesYaml);
            names = AppSecretReferences.Collect(run.SourceType, source.Yaml, source.ValuesYaml, run.ManagedSecretKeys());
        }
        catch (Exception error) when (error is ManifestFormatException or YamlDotNet.Core.YamlException)
        {
            // Sources are validated on save; the renderer reports the same error in detail.
            return (Resolved.None, null);
        }
        return names.Count + variables.Count == 0
            ? (Resolved.None, null)
            : await ResolveNamesAsync(run, environmentId, names, variables, fromRender: false, ct);
    }

    /// <summary>
    /// Values of the secrets <paramref name="names"/> and of <paramref name="variables"/> from the snapshot's groups (checked again: a group may have been
    /// deleted, or its scopes changed, since the save); an error when a group or a name is missing or a value unreadable.
    /// Scopes are matched with the application's current environment (a label, not part of the snapshot).
    /// </summary>
    private async Task<(Resolved?, string?)> ResolveNamesAsync(AppRun run, Guid? environmentId, IReadOnlyList<string> names, IReadOnlyList<string> variables,
        bool fromRender, CancellationToken ct)
    {
        var groupIds = run.VariableGroupIds();
        var groups = await variableGroups.ListByIdsAsync(run.WorkspaceId, groupIds, ct);
        if (groupIds.Count != groups.Count)
            return (null, "A variable group of this application no longer exists. Attach existing groups and save the application, then start a new run. Nothing was applied.");
        var denied = SecretResolution.Denied(groups, run.ClusterId, run.Namespace, environmentId);
        if (denied.Count > 0)
            return (null, $"Variable group(s) {string.Join(", ", denied.Select(g => $"`{g.Name}`"))} may not be used in namespace `{run.Namespace}` of this cluster or in this environment (see the group's scopes). Nothing was applied.");

        var lookup = await resolution.ResolveAsync(run.WorkspaceId, groupIds, names, ct);
        if (lookup.Missing.Count > 0)
        {
            var list = string.Join(", ", lookup.Missing.Select(m => $"`{m}`"));
            if (fromRender)
                return (null, lookup.Missing.Count == 1
                    ? $"The rendered manifests reference secret {list}, which is not in the application's variable groups. Add it to a group, or attach the group that holds it. Nothing was applied."
                    : $"The rendered manifests reference secrets {list}, which are not in the application's variable groups. Add them to a group, or attach the group that holds them. Nothing was applied.");
            return (null, lookup.Missing.Count == 1
                ? $"Secret {list} no longer exists in the application's variable groups. Nothing was applied."
                : $"Secrets {list} no longer exist in the application's variable groups. Nothing was applied.");
        }
        var variableLookup = await variableResolution.ResolveAsync(run.WorkspaceId, groupIds, variables, ct);
        if (variableLookup.Missing.Count > 0) return (null, MissingVariables(variableLookup.Missing, fromRender));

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
                return (null,
                    $"Secret `{secret.Name}` could not be decrypted (the encryption keys of this installation changed). Set its value again on the Secrets page, then start a new run.");
            }
        }
        return (new Resolved(values, lookup.AppliedAll(), variableLookup.AppliedAll(), groups.ToDictionary(g => g.Id, g => g.Name)), null);
    }

    private static string MissingVariables(IReadOnlyList<string> missing, bool fromRender)
    {
        var list = string.Join(", ", missing.Select(m => $"`{m}`"));
        var one = missing.Count == 1;
        if (fromRender)
            return one
                ? $"The rendered manifests reference variable {list}, which is not in the application's variable groups. Add it to a group, or attach the group that holds it. Nothing was applied."
                : $"The rendered manifests reference variables {list}, which are not in the application's variable groups. Add them to a group, or attach the group that holds them. Nothing was applied.";
        return one
            ? $"Variable {list} no longer exists in the application's variable groups. Nothing was applied."
            : $"Variables {list} no longer exist in the application's variable groups. Nothing was applied.";
    }

    /// <summary>Log text: <c>NAME from group</c>, by name (the run page shows the values).</summary>
    private static string DescribeVariables(Resolved resolved) =>
        string.Join(", ", resolved.Variables.OrderBy(v => v.Key, StringComparer.Ordinal)
            .Select(v => $"{v.Key} from {resolved.GroupNames.GetValueOrDefault(v.Value.GroupId)}"));

    /// <summary>Log text: <c>NAME (vN) from group</c>, by name (names and versions only).</summary>
    private static string Describe(Resolved resolved) =>
        string.Join(", ", resolved.Versions.OrderBy(v => v.Key, StringComparer.Ordinal)
            .Select(v => $"{v.Key} (v{v.Value.Version}) from {resolved.GroupNames.GetValueOrDefault(v.Value.GroupId)}"));

    /// <summary>Why references outside a Secret stop the run (paths only, at most <see cref="MaxListedPaths"/>).</summary>
    private static string Misplaced(IReadOnlyList<PlaceholderIssue> misplaced)
    {
        return $"The rendered manifests reference workspace secrets outside a Secret ({Paths(misplaced)}). TimeOps resolves "
               + $"{SecretPlaceholders.Reference("NAME")} only in the stringData or data values of a kind: Secret: put the value in a Secret "
               + $"and read it with secretKeyRef, set it in the application's values instead, or write {SecretPlaceholders.Escape} to keep "
               + "the text. Nothing was applied.";
    }

    private static string MisplacedVariables(IReadOnlyList<PlaceholderIssue> misplaced) =>
        $"The rendered manifests use workspace variables where TimeOps does not resolve them ({Paths(misplaced)}): a key, apiVersion, kind, "
        + "metadata.name, metadata.namespace, or the base64 data of a Secret (use stringData). Set it in the application's values instead, or write "
        + $"{SecretPlaceholders.Escape} to keep the text. Nothing was applied.";

    private static string Paths(IReadOnlyList<PlaceholderIssue> issues) =>
        string.Join(", ", issues.Take(MaxListedPaths).Select(m => $"`{m.Path}`"))
        + (issues.Count > MaxListedPaths ? $" and {issues.Count - MaxListedPaths} more" : "");

    /// <summary>The managed Secret: one <c>stringData</c> key per workspace secret, in the application's namespace.</summary>
    private static Manifest ManagedSecret(string name, string @namespace, IReadOnlyList<string> keys, IReadOnlyDictionary<string, string> values)
    {
        var data = new System.Text.Json.Nodes.JsonObject();
        foreach (var key in keys) data[key] = values[key];
        var body = new System.Text.Json.Nodes.JsonObject
        {
            [ApiVersionField] = KnownKinds.CoreVersion,
            [KindField] = KnownKinds.Secret,
            [Manifest.MetadataField] = new System.Text.Json.Nodes.JsonObject { [Manifest.NameField] = name, [Manifest.NamespaceField] = @namespace },
            [SecretTypeField] = ManagedSecretType,
            [StringDataField] = data,
        };
        return new Manifest(KnownKinds.CoreVersion, KnownKinds.Secret, name, @namespace, body, null);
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

    /// <summary>
    /// Fetch source: resolve the revision, check the commit out (owner = this run), read what the path holds. Failures are
    /// the step's error (engine messages are masked); the snapshot of a failed read is deleted here.
    /// </summary>
    private async Task<(GitFetch?, string?)> FetchAsync(AppRun run, AppRunReporter reporter, Outcome outcome, CancellationToken ct)
    {
        if (run.SourceRepositoryId is not { } repositoryId) return (null, GitSourceMissing);
        var repository = await sourceRepositories.FindAsync(run.WorkspaceId, repositoryId, ct);
        if (repository is null) return (null, RepositoryGone);
        SourceLocation location;
        try
        {
            location = SourceLocation.Parse(repository.Url, run.WorkspaceId.ToString(), sourcesOptions.Value);
        }
        catch (SourceException error)
        {
            return (null, error.Message);
        }
        SourceCredentials credentials = SourceCredentials.None;
        if (repository.CredentialId is { } credentialId)
        {
            var credential = await credentialStore.FindAsync(run.WorkspaceId, credentialId, ct);
            if (credential is null) return (null, CredentialGone);
            try
            {
                credentials = GitCredentials.From(credential, secrets);
            }
            catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or FormatException)
            {
                return (null, TokenUnreadable);
            }
        }
        var revision = run.SourceRevision ?? App.DefaultSourceRevision;
        reporter.Line($"Repository {repository.Name} ({repository.NormalizedUrl}), path {run.SourcePath ?? RootPath}");

        SourceSnapshot? snapshot = null;
        try
        {
            var resolvedRevision = await sourceFetcher.ResolveAsync(location, credentials, revision, ct);
            reporter.Line(resolvedRevision.Ref is null
                ? $"Revision {revision} → {Short(resolvedRevision.Sha)}"
                : $"Revision {revision} → {Short(resolvedRevision.Sha)} ({resolvedRevision.Ref})");
            snapshot = await sourceFetcher.CheckoutAsync(location, credentials, resolvedRevision, new CheckoutOptions(run.SourcePath),
                new WorkOwner(SourceOwners.AppRun, run.Id), ct);
            var commit = snapshot.Commit;
            outcome.Commit = (commit.Sha, resolvedRevision.Ref, commit.Subject);
            reporter.Line($"Commit {Short(commit.Sha)} by {commit.Author}: {commit.Subject} ({snapshot.FileCount} files)");
            var content = GitSourceLayout.Read(snapshot.RootPath, run.ValueFiles());
            reporter.Line(content.Kind == GitSourceKind.HelmChart
                ? $"Helm chart{(content.ValueFiles.Count > 0 ? $" with {content.ValueFiles.Count} value file(s)" : "")}"
                : "Plain YAML manifests");
            return (new GitFetch(snapshot, content), null);
        }
        catch (Exception error) when (error is SourceException or GitSourceException)
        {
            await DisposeQuietlyAsync(snapshot, run.Id);
            return (null, error is SourceException { Kind: SourceErrorKind.AuthenticationFailed } ? AuthenticationHint + error.Message : error.Message);
        }
        catch
        {
            await DisposeQuietlyAsync(snapshot, run.Id);
            throw;
        }
    }

    /// <summary>
    /// Deletes a snapshot; a failure is logged, never thrown: it must not turn the run's outcome (or its real error) into
    /// another one. The cache worker removes what is left once the run has ended.
    /// </summary>
    private async Task DisposeQuietlyAsync(SourceSnapshot? snapshot, Guid runId)
    {
        if (snapshot is null) return;
        try
        {
            await snapshot.DisposeAsync();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(error, "Could not delete the source snapshot of application run {RunId}; the cache worker removes it later", runId);
        }
    }

    /// <summary>Owns a fetched snapshot for the rest of the run and deletes it quietly at the end (<see cref="DisposeQuietlyAsync"/>).</summary>
    private sealed class SnapshotLease(AppRunExecutionService owner, SourceSnapshot? snapshot, Guid runId) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(owner.DisposeQuietlyAsync(snapshot, runId));
    }

    private static string Short(string sha) => sha.Length > ShortShaLength ? sha[..ShortShaLength] : sha;

    /// <summary>OCI charts are addressed by their <c>oci://</c> reference (repo URL, plus the chart name when given).</summary>
    private static string? ChartReference(AppRun run) =>
        run.SourceType != AppSourceType.Oci ? run.Chart
        : string.IsNullOrWhiteSpace(run.Chart) ? run.RepoUrl
        : $"{run.RepoUrl!.TrimEnd('/')}/{run.Chart}";

    /// <summary>The plan's conflicts by kind: unowned, owned by an existing application (named), owned by a missing one.</summary>
    private async Task<string> DescribeConflictsAsync(Guid workspaceId, IReadOnlyList<ObjectResult> results, CancellationToken ct)
    {
        var conflicts = results.Where(r => r.Action == ObjectAction.Conflict).ToList();
        var owned = conflicts.Where(r => r.ConflictOwner is not null)
            .GroupBy(r => r.ConflictOwner!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var ids = owned.Keys.Select(k => Guid.TryParse(k, out var id) ? id : (Guid?)null).OfType<Guid>().ToList();
        var names = await apps.ListNamesAsync(workspaceId, ids, ct);

        var live = new Dictionary<string, int>(StringComparer.Ordinal);
        var missing = 0;
        foreach (var (owner, count) in owned)
        {
            if (Guid.TryParse(owner, out var id) && names.TryGetValue(id, out var name)) live[name] = live.GetValueOrDefault(name) + count;
            else missing += count;
        }
        return AppConflictMessages.Describe(conflicts.Count(r => r.ConflictOwner is null), live, missing);
    }

    private static ChartSourceType ToSource(AppSourceType source) => source switch
    {
        AppSourceType.Oci => ChartSourceType.Oci,
        AppSourceType.Yaml => ChartSourceType.Yaml,
        AppSourceType.HelmRepo => ChartSourceType.HelmRepo,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Git sources render from their fetched path."),
    };
}
