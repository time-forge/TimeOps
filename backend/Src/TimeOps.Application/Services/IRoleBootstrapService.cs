namespace TimeOps.Application.Services;

/// <summary>Runs on startup, after migrations.</summary>
public interface IRoleBootstrapService
{
    /// <summary>Creates every missing role of the fixed list (<c>Roles.All</c>). Idempotent.</summary>
    Task EnsureRolesAsync(CancellationToken ct);
}
