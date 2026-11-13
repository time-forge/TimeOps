using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Servers list filter and order; null = any. <see cref="Search"/> is lowercase and matches the name or host. <see cref="SortBy"/>
/// is a property name (first letter case-insensitive); null = <see cref="Server.Name"/>.
/// </summary>
public sealed record ServerFilter(ServerStatus? Status, string? Search, string? SortBy = null, bool Descending = false);

/// <summary>A server to sample, across workspaces (only the monitoring worker lists these).</summary>
public sealed record ServerRef(Guid WorkspaceId, Guid ServerId);

public interface IServerRepository : IRepository<Server>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<Server?> FindAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    /// <summary>In <see cref="ServerFilter.SortBy"/> order (then id): the servers matching <paramref name="filter"/> after <paramref name="skip"/>, and how many match in all.</summary>
    Task<(IReadOnlyList<Server> Items, int Total)> ListAsync(Guid workspaceId, ServerFilter filter, int skip, int take, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptServerId, CancellationToken ct);

    /// <summary>True when a server not in <paramref name="exceptServerIds"/> uses the credential.</summary>
    Task<bool> IsCredentialInUseAsync(Guid workspaceId, Guid credentialId, IReadOnlyCollection<Guid> exceptServerIds, CancellationToken ct);

    /// <summary>Servers logging in with any of the credentials, by name (one query for a whole list); no tracking.</summary>
    Task<IReadOnlyList<Server>> ListUsingCredentialsAsync(Guid workspaceId, IReadOnlyCollection<Guid> credentialIds, CancellationToken ct);

    /// <summary>
    /// Every server of every workspace. The one cross-workspace query: the monitoring worker samples all of them,
    /// then loads each through <see cref="FindAsync"/> with its workspace id.
    /// </summary>
    Task<IReadOnlyList<ServerRef>> ListMonitoringTargetsAsync(CancellationToken ct);

    ValueTask AddSampleAsync(ServerMetricSample sample, CancellationToken ct);

    /// <summary>
    /// Saves, or returns false when the server changed (<see cref="Server.ConnectionVersion"/>) or was deleted since
    /// it was loaded. For the monitoring worker, whose results are worthless once the connection changed.
    /// </summary>
    Task<bool> TrySaveChangesAsync(CancellationToken ct);

    /// <summary>Samples since <paramref name="since"/>, oldest first.</summary>
    Task<IReadOnlyList<ServerMetricSample>> ListSamplesAsync(Guid workspaceId, Guid serverId, DateTime since, CancellationToken ct);

    /// <summary>Retention (worker, all workspaces): deletes samples older than <paramref name="cutoff"/>; returns the count.</summary>
    Task<int> DeleteSamplesBeforeAsync(DateTime cutoff, CancellationToken ct);
}
