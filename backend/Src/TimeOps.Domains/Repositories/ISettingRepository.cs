using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Settings sections. <c>workspaceId</c> null reads the installation-wide row (the one exception to "every method
/// filters by a workspace": installation sections belong to none).
/// </summary>
public interface ISettingRepository : IRepository<Setting>
{
    /// <summary>Tracked; null when the section was never saved at that scope.</summary>
    Task<Setting?> FindAsync(Guid? workspaceId, string key, CancellationToken ct);

    /// <summary>Saves; false when a unique key index refused a second row (a concurrent first save).</summary>
    Task<bool> TrySaveAsync(CancellationToken ct);
}
