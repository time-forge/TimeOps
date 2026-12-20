using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Discovery;
using TimeOps.Kubernetes.Health;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Apply;

/// <summary>
/// Server-side apply of a render (spec "Apply", "Plan", "Ownership", "Inventory and prune", "Generated secrets").
/// Plan sends the same requests with <c>dryRun=All</c>. Messages and diffs never contain values.
/// </summary>
public sealed class ServerSideApplier(TimeProvider? time = null, TimeSpan? pollInterval = null) : IManifestApplier
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);
    private const string GoneMessage = "already gone";
    private const string HookRunsOnApplyMessage = "hook, runs on apply";
    private const string HookDeletedSucceededMessage = "deleted after it succeeded (hook-delete-policy hook-succeeded)";
    private const string HookDeletedFailedMessage = "deleted after it failed (hook-delete-policy hook-failed)";
    private const string KeptByPolicyMessage = "kept: helm.sh/resource-policy keep";
    private const string NotOwnedMessage = "not managed by this application any more";

    private readonly HealthWaiter _waiter = new(time ?? TimeProvider.System, pollInterval ?? DefaultPollInterval);

    private const string SpecField = "spec";
    private const string NotServedMessage = "custom resource; its CRD is applied in this run";
    private const string KeptMessage = "kept from the cluster: ";
    private const string NeverDeletedMessage = "never deleted by TimeOps";
    private const string NamespaceCreatedMessage = "the application namespace is created";

    public Task<ApplyOutcome> PlanAsync(IClusterSession session, IReadOnlyList<Manifest> manifests, IReadOnlyList<InventoryItem> previous,
        ApplyOptions options, IApplyReporter reporter, CancellationToken ct) =>
        RunAsync(session, manifests, previous, options, reporter, dryRun: true, ct);

    public Task<ApplyOutcome> ApplyAsync(IClusterSession session, IReadOnlyList<Manifest> manifests, IReadOnlyList<InventoryItem> previous,
        ApplyOptions options, IApplyReporter reporter, CancellationToken ct) =>
        RunAsync(session, manifests, previous, options, reporter, dryRun: false, ct);

    public async Task<ApplyOutcome> UninstallAsync(IClusterSession session, IReadOnlyList<InventoryItem> inventory, ApplyOptions options,
        IApplyReporter reporter, CancellationToken ct)
    {
        var run = new Run(session, options, reporter, dryRun: false);
        try
        {
            await reporter.StepAsync(ApplySteps.Delete, ct).ConfigureAwait(false);
            var deleted = await DeleteAllAsync(run, inventory, ObjectAction.Delete, ct).ConfigureAwait(false);
            await reporter.StepAsync(ApplySteps.WaitForDeletion, ct).ConfigureAwait(false);
            var error = await _waiter.WaitGoneAsync(session, deleted, options.HealthTimeout, ct).ConfigureAwait(false);
            return error is null
                ? new ApplyOutcome(run.Results, [], Succeeded: true, Error: null)
                : Failed(run, inventory, [], error);
        }
        catch (Exception e) when (e is KubeApiException)
        {
            return Failed(run, inventory, [], e.Message);
        }
        catch (Exception e)
        {
            // Nothing is forgotten: the inventory stays as it was; already-deleted objects count as gone next time.
            throw new ApplyAbortedException(Aborted(run, inventory, [], e.Message), e);
        }
    }

    /// <summary>One object ready to send: normalized, stamped, with its REST path.</summary>
    private sealed record Prepared(Manifest Manifest, ResourceRef Resource, string Path, bool CrdPending)
    {
        public string Display => KnownKinds.Display(Manifest.Kind, Manifest.Namespace, Manifest.Name);

        public bool IsCrd => KnownKinds.IsCrd(Manifest.Group, Manifest.Kind);
    }

    private sealed class Run(IClusterSession session, ApplyOptions options, IApplyReporter reporter, bool dryRun)
    {
        public IClusterSession Session { get; } = session;
        public ApplyOptions Options { get; } = options;
        public IApplyReporter Reporter { get; } = reporter;
        public bool DryRun { get; } = dryRun;
        public List<ObjectResult> Results { get; } = [];
        public Dictionary<string, bool> NamespaceExists { get; } = new(StringComparer.Ordinal);

        public void Report(string key, ObjectAction action, string display, IReadOnlyList<string>? paths = null, string? message = null,
            string? conflictOwner = null)
        {
            paths ??= [];
            Results.Add(new ObjectResult(key, action, paths, message, conflictOwner));
            var detail = paths.Count > 0 ? ": " + string.Join(", ", paths) : message is null ? "" : $" ({message})";
            Reporter.Line($"{action.ToString().ToLowerInvariant()} {display}{detail}");
        }
    }

    private async Task<ApplyOutcome> RunAsync(IClusterSession session, IReadOnlyList<Manifest> manifests, IReadOnlyList<InventoryItem> previous,
        ApplyOptions options, IApplyReporter reporter, bool dryRun, CancellationToken ct)
    {
        var run = new Run(session, options, reporter, dryRun);
        var applied = new List<InventoryItem>();
        try
        {
            var prepared = await PrepareAsync(session, manifests, options, ct).ConfigureAwait(false);
            // Hooks run on the event they name: install hooks on the first apply, upgrade hooks afterwards. Hooks for other
            // events (test, delete, rollback) were left out by PrepareAsync.
            var (pre, post) = HelmHooks.PhasesFor(options.Upgrade);
            var preHooks = prepared.Where(p => p.Manifest.Hook is { } h && h.HasFlag(pre)).OrderBy(p => HelmHooks.Weight(p.Manifest.Body)).ToList();
            var main = prepared.Where(p => p.Manifest.Hook is null).ToList();
            var postHooks = prepared.Where(p => p.Manifest.Hook is { } h && h.HasFlag(post)).OrderBy(p => HelmHooks.Weight(p.Manifest.Body)).ToList();

            if (!dryRun) await reporter.StepAsync(ApplySteps.Apply, ct).ConfigureAwait(false);
            await EnsureNamespaceAsync(run, prepared, ct).ConfigureAwait(false);

            var error = await ApplyHooksAsync(run, preHooks, ct).ConfigureAwait(false);
            if (error is not null) return Failed(run, previous, applied, error);

            var crds = new List<Prepared>();
            foreach (var item in main)
            {
                if (!item.IsCrd && crds.Count > 0 && !dryRun)
                {
                    // Custom resources need their CRD established (and discovery refreshed) before they can be applied.
                    error = await _waiter.WaitAsync(session, [.. crds.Select(c => c.Manifest)], options.HealthTimeout, reporter, ct).ConfigureAwait(false);
                    if (error is not null) return Failed(run, previous, applied, error);
                    session.Discovery.Invalidate();
                    crds.Clear();
                }
                error = await ApplyObjectAsync(run, item, hook: false, ct).ConfigureAwait(false);
                if (error is not null) return Failed(run, previous, applied, error);
                if (dryRun) continue;
                applied.Add(InventoryItem.From(item.Manifest));
                if (item.IsCrd) crds.Add(item);
            }

            var rendered = main.Select(p => p.Manifest.Key).ToHashSet(StringComparer.Ordinal);
            var stale = previous.Where(p => !rendered.Contains(p.Key)).ToList();
            if (dryRun)
            {
                foreach (var old in Reverse(stale))
                {
                    var display = KnownKinds.Display(old.Kind, old.Namespace, old.Name);
                    if (KnownKinds.IsNeverDeleted(old.Group, old.Kind))
                        run.Report(old.Key, ObjectAction.Kept, display, message: NeverDeletedMessage);
                    else if (await IsKeptByPolicyAsync(run, old, ct).ConfigureAwait(false))
                        run.Report(old.Key, ObjectAction.Kept, display, message: KeptByPolicyMessage);
                    else
                        run.Report(old.Key, ObjectAction.Prune, display);
                }
                return new ApplyOutcome(run.Results, previous, Succeeded: true, Error: null);
            }

            await reporter.StepAsync(ApplySteps.WaitForHealth, ct).ConfigureAwait(false);
            error = await _waiter.WaitAsync(session, [.. main.Select(m => m.Manifest)], options.HealthTimeout, reporter, ct).ConfigureAwait(false)
                ?? await ApplyHooksAsync(run, postHooks, ct).ConfigureAwait(false);
            if (error is not null) return Failed(run, previous, applied, error);

            await reporter.StepAsync(ApplySteps.Prune, ct).ConfigureAwait(false);
            await DeleteAllAsync(run, stale, ObjectAction.Prune, ct).ConfigureAwait(false);
            return new ApplyOutcome(run.Results, applied, Succeeded: true, Error: null);
        }
        catch (Exception e) when (e is UnknownKindException or KubeApiException)
        {
            return Failed(run, previous, applied, e.Message);
        }
        catch (Exception e) when (!dryRun)
        {
            // Cancelled, connection lost, client timeout: objects may already exist. Hand back what was applied.
            throw new ApplyAbortedException(Aborted(run, previous, applied, e.Message), e);
        }
    }

    private static ApplyOutcome Aborted(Run run, IReadOnlyList<InventoryItem> previous, List<InventoryItem> applied, string error) =>
        new(run.Results, previous.Concat(applied).DistinctBy(i => i.Key, StringComparer.Ordinal).ToList(), Succeeded: false, error);

    /// <summary>
    /// Hooks run in order, each waited for (a hook Job must succeed); they are not part of the inventory. Their
    /// <c>helm.sh/hook-delete-policy</c> decides what is deleted afterwards, as Helm does: <c>hook-failed</c> deletes
    /// only the hook that failed; <c>hook-succeeded</c> deletes once every hook of the phase has succeeded, in reverse
    /// order (a hook Job's ServiceAccount and RBAC are hooks too and must outlive the Job). The earlier run's object is
    /// deleted before the hook is created again, see <see cref="ApplyObjectAsync"/>.
    /// </summary>
    private async Task<string?> ApplyHooksAsync(Run run, List<Prepared> hooks, CancellationToken ct)
    {
        foreach (var hook in hooks)
        {
            var error = await ApplyObjectAsync(run, hook, hook: true, ct).ConfigureAwait(false);
            if (error is not null) return error;
            if (run.DryRun) continue;
            error = await _waiter.WaitAsync(run.Session, [hook.Manifest], run.Options.HealthTimeout, run.Reporter, ct).ConfigureAwait(false);
            if (error is null) continue;
            await DeleteHookByPolicyAsync(run, hook, HookDeletePolicy.HookFailed, HookDeletedFailedMessage, ct).ConfigureAwait(false);
            return error;
        }
        if (run.DryRun) return null;
        foreach (var hook in Enumerable.Reverse(hooks))
            await DeleteHookByPolicyAsync(run, hook, HookDeletePolicy.HookSucceeded, HookDeletedSucceededMessage, ct).ConfigureAwait(false);
        return null;
    }

    private static async Task DeleteHookByPolicyAsync(Run run, Prepared hook, HookDeletePolicy when, string message, CancellationToken ct)
    {
        if (!HelmHooks.DeletePolicy(hook.Manifest.Body).HasFlag(when) || KnownKinds.IsNeverDeleted(hook.Manifest.Group, hook.Manifest.Kind)
            || ResourcePolicy.IsKept(hook.Manifest.Body))
            return;
        await run.Session.Rest.DeleteAsync(hook.Path, ct).ConfigureAwait(false);
        run.Reporter.Line($"{hook.Display}: {message}");
    }

    /// <summary>The plan's view of a prune: the live object carries <c>helm.sh/resource-policy: keep</c>.</summary>
    private static async Task<bool> IsKeptByPolicyAsync(Run run, InventoryItem item, CancellationToken ct)
    {
        try
        {
            var resource = await run.Session.Discovery.ResolveAsync(item.ApiVersion, item.Kind, ct).ConfigureAwait(false);
            var live = await run.Session.Rest.GetAsync(KubeRest.ObjectPath(resource, item.Namespace, item.Name), ct).ConfigureAwait(false);
            return live is not null && Ownership.OwnerOf(live) == run.Options.AppId.ToString() && ResourcePolicy.IsKept(live);
        }
        catch (Exception e) when (e is UnknownKindException or KubeApiException)
        {
            return false;   // the plan stays a plan: the apply reports what really happens
        }
    }

    /// <summary>
    /// Deletes inventory items in reverse apply order. Namespaces and CRDs are kept; so is anything another application
    /// (or nobody) manages now. Returns what was deleted, to wait for.
    /// </summary>
    private async Task<List<(string Display, string Path)>> DeleteAllAsync(Run run, IReadOnlyList<InventoryItem> items, ObjectAction action,
        CancellationToken ct)
    {
        var deleted = new List<(string, string)>();
        foreach (var item in Reverse(items))
        {
            var display = KnownKinds.Display(item.Kind, item.Namespace, item.Name);
            if (KnownKinds.IsNeverDeleted(item.Group, item.Kind))
            {
                run.Report(item.Key, ObjectAction.Kept, display, message: NeverDeletedMessage);
                continue;
            }
            ResourceRef resource;
            try
            {
                resource = await run.Session.Discovery.ResolveAsync(item.ApiVersion, item.Kind, ct).ConfigureAwait(false);
            }
            catch (UnknownKindException)
            {
                run.Report(item.Key, action, display, message: GoneMessage);   // its CRD is gone, so is the object
                continue;
            }
            var path = KubeRest.ObjectPath(resource, item.Namespace, item.Name);
            var live = await run.Session.Rest.GetAsync(path, ct).ConfigureAwait(false);
            if (live is null)
            {
                run.Report(item.Key, action, display, message: GoneMessage);
                continue;
            }
            if (Ownership.OwnerOf(live) != run.Options.AppId.ToString())
            {
                run.Report(item.Key, ObjectAction.Kept, display, message: NotOwnedMessage);
                continue;
            }
            if (ResourcePolicy.IsKept(live))
            {
                run.Report(item.Key, ObjectAction.Kept, display, message: KeptByPolicyMessage);
                continue;
            }
            await run.Session.Rest.DeleteAsync(path, ct).ConfigureAwait(false);
            run.Report(item.Key, action, display);
            deleted.Add((display, path));
        }
        return deleted;
    }

    private static IEnumerable<InventoryItem> Reverse(IEnumerable<InventoryItem> items) =>
        items.Select((item, i) => (item, i))
            .OrderByDescending(x => ManifestOrder.Rank(x.item.Group, x.item.Kind)).ThenByDescending(x => x.i)
            .Select(x => x.item);

    private static ApplyOutcome Failed(Run run, IReadOnlyList<InventoryItem> previous, List<InventoryItem> applied, string error)
    {
        run.Reporter.Line("error: " + error);
        var inventory = previous.Concat(applied).DistinctBy(i => i.Key, StringComparer.Ordinal).ToList();
        return new ApplyOutcome(run.Results, inventory, Succeeded: false, error);
    }

    private static async Task<List<Prepared>> PrepareAsync(IClusterSession session, IReadOnlyList<Manifest> manifests, ApplyOptions options,
        CancellationToken ct)
    {
        var list = new List<Prepared>();
        var (pre, post) = HelmHooks.PhasesFor(options.Upgrade);
        foreach (var manifest in ManifestOrder.Sort(manifests.Where(m => m.Hook is not { } hook || hook.HasFlag(pre) || hook.HasFlag(post))))
        {
            ResourceRef resource;
            var pending = false;
            try
            {
                resource = await session.Discovery.ResolveAsync(manifest.ApiVersion, manifest.Kind, ct).ConfigureAwait(false);
            }
            catch (UnknownKindException) when (FromCrdInRender(manifests, manifest) is { } fromCrd)
            {
                resource = fromCrd;
                pending = true;
            }
            var normalized = ResourceDiscovery.Normalize(manifest, resource, options.Namespace);
            Ownership.Stamp(normalized.Body, options.AppId, options.Revision);
            list.Add(new Prepared(normalized, resource, KubeRest.ObjectPath(resource, normalized.Namespace, normalized.Name), pending));
        }
        return list;
    }

    /// <summary>A kind the cluster does not serve yet but a CRD in the same render defines.</summary>
    private static ResourceRef? FromCrdInRender(IReadOnlyList<Manifest> manifests, Manifest manifest)
    {
        foreach (var crd in manifests.Where(m => KnownKinds.IsCrd(m.Group, m.Kind)))
        {
            var spec = crd.Body[SpecField];
            if ((string?)spec?["group"] == manifest.Group && (string?)spec?["names"]?["kind"] == manifest.Kind &&
                (string?)spec?["names"]?["plural"] is { } plural)
                return new ResourceRef(manifest.Group, manifest.Version, plural, (string?)spec?["scope"] != "Cluster");
        }
        return null;
    }

    /// <summary>The application namespace is created when missing and the render does not hold it (not in the inventory).</summary>
    private static async Task EnsureNamespaceAsync(Run run, List<Prepared> prepared, CancellationToken ct)
    {
        var ns = run.Options.Namespace;
        if (prepared.Any(p => KnownKinds.IsNamespace(p.Manifest.Group, p.Manifest.Kind) && p.Manifest.Name == ns)) return;
        if (await NamespaceExistsAsync(run, ns, ct).ConfigureAwait(false)) return;

        var body = new JsonObject
        {
            ["apiVersion"] = KnownKinds.CoreVersion,
            ["kind"] = KnownKinds.Namespace,
            [Manifest.MetadataField] = new JsonObject { [Manifest.NameField] = ns },
        };
        Ownership.Stamp(body, run.Options.AppId, run.Options.Revision);
        var key = new InventoryItem(KnownKinds.CoreVersion, KnownKinds.Namespace, null, ns).Key;
        if (!run.DryRun)
        {
            var path = KubeRest.ObjectPath(new ResourceRef(KnownKinds.CoreGroup, KnownKinds.CoreVersion, "namespaces", false), null, ns);
            await run.Session.Rest.ApplyAsync(path, body, dryRun: false, ct).ConfigureAwait(false);
            run.NamespaceExists[ns] = true;
        }
        run.Report(key, ObjectAction.Create, KnownKinds.Display(KnownKinds.Namespace, null, ns), message: NamespaceCreatedMessage);
    }

    private static async Task<bool> NamespaceExistsAsync(Run run, string ns, CancellationToken ct)
    {
        if (run.NamespaceExists.TryGetValue(ns, out var exists)) return exists;
        var path = KubeRest.ObjectPath(new ResourceRef(KnownKinds.CoreGroup, KnownKinds.CoreVersion, "namespaces", false), null, ns);
        exists = await run.Session.Rest.GetAsync(path, ct).ConfigureAwait(false) is not null;
        run.NamespaceExists[ns] = exists;
        return exists;
    }

    /// <returns>An error that stops the run, or null.</returns>
    private async Task<string?> ApplyObjectAsync(Run run, Prepared item, bool hook, CancellationToken ct)
    {
        var manifest = item.Manifest;
        // Dry-run cannot reach objects whose namespace or CRD does not exist yet: they are created by this run.
        var unreachable = item.CrdPending ||
            (manifest.Namespace is { } ns && !await NamespaceExistsAsync(run, ns, ct).ConfigureAwait(false));
        if (unreachable && run.DryRun)
        {
            run.Report(manifest.Key, ObjectAction.Create, item.Display, message: item.CrdPending ? NotServedMessage : null);
            return null;
        }

        var live = unreachable ? null : await run.Session.Rest.GetAsync(item.Path, ct).ConfigureAwait(false);
        if (live is not null && Ownership.OwnerOf(live) is var owner && owner != run.Options.AppId.ToString())
        {
            var reason = owner is null ? "exists and is not managed by TimeOps" : $"is managed by application {owner}";
            if (owner is not null || !run.Options.AdoptExisting)
            {
                run.Report(manifest.Key, ObjectAction.Conflict, item.Display, message: reason, conflictOwner: owner);
                if (!run.DryRun)
                    return owner is null ? $"{item.Display} {reason} (enable adoptExisting to take it over)" : $"{item.Display} {reason}";
                return null;
            }
        }

        if (hook)
        {
            if (run.DryRun)
            {
                run.Report(manifest.Key, live is null ? ObjectAction.Create : ObjectAction.Update, item.Display, message: HookRunsOnApplyMessage);
                return null;
            }
            if (live is not null && HelmHooks.DeletePolicy(manifest.Body).HasFlag(HookDeletePolicy.BeforeHookCreation)
                && !KnownKinds.IsNeverDeleted(manifest.Group, manifest.Kind)
                && !ResourcePolicy.IsKept(live) && !ResourcePolicy.IsKept(manifest.Body))
            {
                // before-hook-creation (Helm's default): the earlier run's object goes first, so the hook runs again
                // (a Job cannot be changed once created). A kept object (helm.sh/resource-policy: keep) is applied over
                // instead: TimeOps never deletes it, and such objects often carry a finalizer that blocks deletion.
                await run.Session.Rest.DeleteAsync(item.Path, ct).ConfigureAwait(false);
                var gone = await _waiter.WaitGoneAsync(run.Session, [(item.Display, item.Path)], run.Options.HealthTimeout, ct).ConfigureAwait(false);
                if (gone is not null) return gone;
                live = null;
            }
        }

        var body = manifest.Body;
        IReadOnlyList<string> kept = [];
        if (manifest.Group == KnownKinds.CoreGroup && manifest.Kind == KnownKinds.Secret)
            (body, kept) = SecretPreserver.Prepare(body, live, run.Options.OverwriteSecrets, run.Options.StoreValues, run.Options.Variables,
                manifest.VariableKeys);

        JsonObject result;
        try
        {
            result = await run.Session.Rest.ApplyAsync(item.Path, body, run.DryRun, ct).ConfigureAwait(false);
        }
        catch (KubeApiException e)
        {
            // A Secret's validation message can quote its data: only the reason is surfaced for Secrets.
            var message = manifest.Kind == KnownKinds.Secret ? $"rejected by the API server ({e.Reason ?? ((int)e.Status).ToString(System.Globalization.CultureInfo.InvariantCulture)})" : e.Message;
            return $"{item.Display}: {message}";
        }

        var keptMessage = kept.Count > 0 ? KeptMessage + string.Join(", ", kept) : null;
        if (live is null)
        {
            run.Report(manifest.Key, ObjectAction.Create, item.Display, message: keptMessage);
            return null;
        }
        var changes = ObjectDiff.Changes(live, result);
        run.Report(manifest.Key, changes.Count == 0 ? ObjectAction.Unchanged : ObjectAction.Update, item.Display, changes, keptMessage);
        return null;
    }
}
