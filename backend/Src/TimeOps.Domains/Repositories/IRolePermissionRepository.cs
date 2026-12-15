namespace TimeOps.Domains.Repositories;

/// <summary>Which role holds which permission (installation-level: the same in every workspace).</summary>
public interface IRolePermissionRepository
{
    Task<IReadOnlySet<string>> ListAsync(Guid roleId, CancellationToken ct);
}
