using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;

namespace TimeOps.Kubernetes.Apply;

public enum ObjectAction
{
    Create,
    Update,
    Unchanged,
    Conflict,
    Prune,
    Kept,
    Delete,
}

/// <summary>What happens (plan) or happened (apply) to one object. <see cref="ChangedPaths"/> never holds values.</summary>
/// <param name="ConflictOwner">For a conflict: the id of the application whose label the object carries; null when no
/// TimeOps application owns it.</param>
public sealed record ObjectResult(string Key, ObjectAction Action, IReadOnlyList<string> ChangedPaths, string? Message,
    string? ConflictOwner = null);

/// <summary>An object the application owns, stored after a successful apply (prune / uninstall set).</summary>
public sealed record InventoryItem(string ApiVersion, string Kind, string? Namespace, string Name)
{
    public string Group => ApiVersion.Contains('/') ? ApiVersion[..ApiVersion.IndexOf('/')] : "";

    /// <summary>Same identity as <see cref="Manifest.Key"/> (the version is not part of it).</summary>
    public string Key => $"{Group}/{Kind}/{Namespace}/{Name}";

    public static InventoryItem From(Manifest manifest) => new(manifest.ApiVersion, manifest.Kind, manifest.Namespace, manifest.Name);
}

/// <param name="Revision">The revision this apply writes (the application's current revision + 1).</param>
/// <param name="Upgrade">
/// False for the application's first successful apply (Helm's install): its <c>pre-install</c> / <c>post-install</c> hooks
/// run. True afterwards (Helm's upgrade): its <c>pre-upgrade</c> / <c>post-upgrade</c> hooks run instead.
/// </param>
/// <param name="StoreValues">
/// Values that must be applied as rendered (the run's resolved secret-store values): a Secret key holding one of them
/// is never replaced by the cluster's value, whatever <paramref name="OverwriteSecrets"/> says. Null = none.
/// </param>
/// <param name="Variables">How workspace variables inside an existing Secret get their new value. Null = none used.</param>
public sealed record ApplyOptions(Guid AppId, int Revision, string Namespace, bool AdoptExisting, bool OverwriteSecrets, TimeSpan HealthTimeout,
    IReadOnlyCollection<string>? StoreValues = null, bool Upgrade = false, VariableMerge? Variables = null);

/// <param name="Inventory">After success: what the application now owns. After a failure: previous ∪ applied.</param>
public sealed record ApplyOutcome(IReadOnlyList<ObjectResult> Results, IReadOnlyList<InventoryItem> Inventory, bool Succeeded, string? Error);

/// <summary>Step names the applier reports through <see cref="IApplyReporter.StepAsync"/>.</summary>
public static class ApplySteps
{
    public const string Apply = "Apply";
    public const string WaitForHealth = "Wait for health";
    public const string Prune = "Prune";
    public const string Delete = "Delete";
    public const string WaitForDeletion = "Wait for deletion";
}

/// <summary>
/// An apply or uninstall stopped by something other than a reported failure (cancellation, lost connection, timeout)
/// after it may have written to the cluster. <see cref="Partial"/> holds what it did so far: its inventory is
/// previous ∪ applied, so callers never forget objects that already exist.
/// </summary>
public sealed class ApplyAbortedException(ApplyOutcome partial, Exception inner) : Exception(inner.Message, inner)
{
    public ApplyOutcome Partial { get; } = partial;
}
