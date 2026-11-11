using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Apply;

public interface IManifestApplier
{
    /// <summary>Dry run: every request uses <c>dryRun=All</c>; nothing is written or deleted.</summary>
    Task<ApplyOutcome> PlanAsync(IClusterSession session, IReadOnlyList<Manifest> manifests, IReadOnlyList<InventoryItem> previous,
        ApplyOptions options, IApplyReporter reporter, CancellationToken ct);

    /// <summary>Apply → wait for health → prune.</summary>
    Task<ApplyOutcome> ApplyAsync(IClusterSession session, IReadOnlyList<Manifest> manifests, IReadOnlyList<InventoryItem> previous,
        ApplyOptions options, IApplyReporter reporter, CancellationToken ct);

    /// <summary>Deletes the inventory in reverse order (never namespaces or CRDs) and waits until it is gone.</summary>
    Task<ApplyOutcome> UninstallAsync(IClusterSession session, IReadOnlyList<InventoryItem> inventory, ApplyOptions options,
        IApplyReporter reporter, CancellationToken ct);
}
