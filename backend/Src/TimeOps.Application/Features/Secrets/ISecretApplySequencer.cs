namespace TimeOps.Application.Features.Secrets;

/// <summary>
/// Starts pending "save and apply" items of secrets and variables (<c>secret_apply_items</c>, one queue): for each cluster without an active run, the next
/// item in order. A busy cluster (or node) leaves it pending; an item that cannot run any more is skipped with a reason.
/// Called after a save and apply, after every application run, and on the application run worker's sweep (so a restart
/// resumes the sequence).
/// </summary>
public interface ISecretApplySequencer
{
    Task AdvanceAsync(CancellationToken ct);
}

/// <summary>Why an application of a "save and apply" was not applied (shown to the user; names only).</summary>
public static class SecretApplyReasons
{
    public const string AppNotFound = "The application was not found.";
    public const string NotUsing = "The application does not use this secret.";
    public const string VariableNotUsing = "The application does not use this variable.";
    public const string NeverApplied = "The application was never applied: there is nothing in the cluster to update. Apply it from its page.";
    public const string NotDeployed = "The application is not deployed any more (uninstalled).";
    public const string ProtectedEnvironment = "Your role may not deploy to this protected environment.";
    public const string Duplicate = "The application is listed twice.";

    public static string NotStarted(string message) => $"The run could not start: {message}";
}
