namespace TimeOps.Application.Services;

/// <summary>Runs on startup, after migrations.</summary>
public interface ICredentialMoveService
{
    /// <summary>
    /// Moves every Git repository token stored on the repository itself (before the credential library) into a named
    /// token credential the repository then uses. Idempotent: a moved repository has no legacy token left.
    /// </summary>
    Task MoveLegacyTokensAsync(CancellationToken ct);
}
