namespace TimeOps.Domains.Repositories;

/// <summary>Which role holds which permission (installation-level: the same in every workspace).</summary>
public interface IRolePermissionRepository
{
    Task<IReadOnlySet<string>> ListAsync(Guid roleId, CancellationToken ct);

    /// <summary>
    /// Adds and removes grants in one save. False when another save changed the same ones meanwhile; nothing is written then.
    /// </summary>
    Task<bool> TryChangeAsync(Guid roleId, IReadOnlyCollection<string> granted, IReadOnlyCollection<string> removed, CancellationToken ct);
}
