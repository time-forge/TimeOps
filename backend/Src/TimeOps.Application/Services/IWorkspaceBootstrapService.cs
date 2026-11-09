namespace TimeOps.Application.Services;

/// <summary>Runs on startup, after migrations.</summary>
public interface IWorkspaceBootstrapService
{
    /// <summary>Creates the "Default" workspace when none exists. Idempotent.</summary>
    Task EnsureDefaultWorkspaceAsync(CancellationToken ct);
}
