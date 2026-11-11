namespace TimeOps.Kubernetes.Manifests;

/// <summary>Maps the <c>helm.sh/hook</c> annotation (comma-separated) to the phase TimeOps runs it in.</summary>
public static class HelmHooks
{
    private const string PreInstall = "pre-install";
    private const string PreUpgrade = "pre-upgrade";
    private const string PostInstall = "post-install";
    private const string PostUpgrade = "post-upgrade";
    private const string TestPrefix = "test";

    /// <summary>The first recognised phase; a test hook wins (it is skipped); null when not a hook TimeOps handles.</summary>
    public static HookPhase? Phase(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return null;
        var hooks = annotation.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (hooks.Any(h => h.StartsWith(TestPrefix, StringComparison.Ordinal))) return HookPhase.Test;
        foreach (var hook in hooks)
        {
            switch (hook)
            {
                case PreInstall: return HookPhase.PreInstall;
                case PreUpgrade: return HookPhase.PreUpgrade;
                case PostInstall: return HookPhase.PostInstall;
                case PostUpgrade: return HookPhase.PostUpgrade;
            }
        }
        return null;
    }
}
