using TimeOps.Domains.Entities;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// The roles system admins manage (installation-level: no workspace id). The writes save themselves, to turn a race into a
/// result, which <c>RoleManager&lt;Role&gt;</c> cannot do.
/// </summary>
public interface IRoleRepository
{
    /// <summary>Every role, system roles included.</summary>
    Task<IReadOnlyList<Role>> ListAsync(CancellationToken ct);

    /// <summary>Tracked.</summary>
    Task<Role?> FindAsync(Guid roleId, CancellationToken ct);

    /// <summary>How many users hold each role, a user with it in several workspaces counted once; a role without users is missing.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountUsersAsync(CancellationToken ct);

    /// <summary>The users holding a workspace role in any workspace.</summary>
    Task<IReadOnlyList<Guid>> ListMemberIdsAsync(Guid roleId, CancellationToken ct);

    /// <summary>False when the name is taken, ignoring case.</summary>
    Task<bool> TryAddAsync(Role role, CancellationToken ct);

    /// <summary>False when the name is taken, ignoring case.</summary>
    Task<bool> TryRenameAsync(Role role, string name, CancellationToken ct);

    /// <summary>Deletes the role with its grants; false when a user holds it.</summary>
    Task<bool> TryDeleteAsync(Role role, CancellationToken ct);
}
