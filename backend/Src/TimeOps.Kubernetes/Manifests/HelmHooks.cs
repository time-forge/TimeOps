using System.Text.Json.Nodes;

namespace TimeOps.Kubernetes.Manifests;

/// <summary>Reads Helm's hook annotations: the events a hook runs on and when its objects are deleted.</summary>
public static class HelmHooks
{
    public const string DeletePolicyAnnotation = "helm.sh/hook-delete-policy";
    public const string WeightAnnotation = "helm.sh/hook-weight";
    /// <summary>Helm's <c>helm.sh/resource-policy: keep</c>: the object outlives prune and uninstall.</summary>
    public const string ResourcePolicyAnnotation = "helm.sh/resource-policy";
    public const string ResourcePolicyKeep = "keep";
    private const string TestPrefix = "test";
    private const string BeforeHookCreation = "before-hook-creation";
    private const string HookSucceeded = "hook-succeeded";
    private const string HookFailed = "hook-failed";

    private static readonly Dictionary<string, HookPhase> Events = new(StringComparer.Ordinal)
    {
        ["pre-install"] = HookPhase.PreInstall,
        ["pre-upgrade"] = HookPhase.PreUpgrade,
        ["post-install"] = HookPhase.PostInstall,
        ["post-upgrade"] = HookPhase.PostUpgrade,
        ["pre-delete"] = HookPhase.Delete,
        ["post-delete"] = HookPhase.Delete,
        ["pre-rollback"] = HookPhase.Rollback,
        ["post-rollback"] = HookPhase.Rollback,
    };

    /// <summary>Every event the annotation names; null when the object is not a hook.</summary>
    public static HookPhase? Phase(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return null;
        HookPhase phases = 0;
        foreach (var hook in annotation.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            phases |= Events.TryGetValue(hook, out var phase) ? phase
                : hook.StartsWith(TestPrefix, StringComparison.Ordinal) ? HookPhase.Test
                : HookPhase.Other;
        return phases == 0 ? null : phases;
    }

    /// <summary>The hook phases an apply runs: install ones on the first apply, upgrade ones afterwards (as Helm).</summary>
    public static (HookPhase Pre, HookPhase Post) PhasesFor(bool upgrade) =>
        upgrade ? (HookPhase.PreUpgrade, HookPhase.PostUpgrade) : (HookPhase.PreInstall, HookPhase.PostInstall);

    /// <summary>
    /// <c>helm.sh/hook-weight</c>: hooks of a phase run by ascending weight (ties keep the kind order, as Helm); 0 when
    /// missing or not a number.
    /// </summary>
    public static int Weight(JsonObject body) =>
        int.TryParse((string?)body[Manifest.MetadataField]?[Manifest.AnnotationsField]?[WeightAnnotation],
            System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var weight) ? weight : 0;

    /// <summary>
    /// <c>helm.sh/hook-delete-policy</c>; Helm's default when the annotation is missing is
    /// <see cref="HookDeletePolicy.BeforeHookCreation"/>.
    /// </summary>
    public static HookDeletePolicy DeletePolicy(JsonObject body)
    {
        var value = (string?)body[Manifest.MetadataField]?[Manifest.AnnotationsField]?[DeletePolicyAnnotation];
        if (string.IsNullOrWhiteSpace(value)) return HookDeletePolicy.BeforeHookCreation;
        HookDeletePolicy policy = 0;
        foreach (var item in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            policy |= item switch
            {
                BeforeHookCreation => HookDeletePolicy.BeforeHookCreation,
                HookSucceeded => HookDeletePolicy.HookSucceeded,
                HookFailed => HookDeletePolicy.HookFailed,
                _ => 0,
            };
        return policy;
    }
}

/// <summary>Whether a live object asks to be kept by prune and uninstall (<c>helm.sh/resource-policy: keep</c>).</summary>
public static class ResourcePolicy
{
    public static bool IsKept(JsonObject? live) =>
        string.Equals((string?)live?[Manifest.MetadataField]?[Manifest.AnnotationsField]?[HelmHooks.ResourcePolicyAnnotation],
            HelmHooks.ResourcePolicyKeep, StringComparison.Ordinal);
}

/// <summary>When a hook's object is deleted (<c>helm.sh/hook-delete-policy</c>).</summary>
[Flags]
public enum HookDeletePolicy
{
    /// <summary>The object of an earlier run is deleted before the hook is created again.</summary>
    BeforeHookCreation = 1,
    /// <summary>Deleted once the hook succeeded.</summary>
    HookSucceeded = 2,
    /// <summary>Deleted when the hook failed.</summary>
    HookFailed = 4,
}
