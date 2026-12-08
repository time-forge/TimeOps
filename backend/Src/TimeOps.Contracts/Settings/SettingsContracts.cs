namespace TimeOps.Contracts.Settings;

/// <summary>Which runtimes the workspace's menus show (spec 2026-12-08-settings-table-design).</summary>
public enum RuntimeMode
{
    /// <summary>Docker and Kubernetes.</summary>
    All,

    /// <summary>Docker only (the default: most teams start there; Kubernetes is opt-in).</summary>
    Docker,
    Kubernetes,
}

/// <summary>Settings → Navigation of a workspace; the defaults when never saved.</summary>
/// <param name="RuntimeMode">Menus shown: <c>docker</c> (default), <c>kubernetes</c> or <c>all</c>. Never hides data or refuses a call.</param>
/// <param name="ChangeToken">Send it back on save to refuse overwriting a newer change; null when never saved.</param>
public sealed record NavigationSettingsResponse(RuntimeMode RuntimeMode, Guid? ChangeToken);

/// <param name="ChangeToken">The token read with the settings; null skips the check (the last save wins).</param>
public sealed record UpdateNavigationSettingsRequest(RuntimeMode RuntimeMode, Guid? ChangeToken = null);
