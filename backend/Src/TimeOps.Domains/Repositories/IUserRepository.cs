using TimeOps.Domains.Entities;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Queries on users that <c>UserManager&lt;User&gt;</c> does not offer. Other writes and lookups go through UserManager;
/// this port only does what it cannot (installation-level: no workspace id).
/// </summary>
public interface IUserRepository
{
    /// <summary>True once any user exists (first-run setup is done).</summary>
    Task<bool> AnyAsync(CancellationToken ct);

    /// <summary>The user exists and is not locked. Asked on every signed-in request.</summary>
    Task<bool> IsActiveAsync(Guid userId, CancellationToken ct);

    /// <summary>Sign-in asks this user for a code; false also when there is no such user.</summary>
    Task<bool> HasTwoFactorAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Locks the user, saved at once; false when there is no such user or it is locked already. New security and
    /// concurrency stamps: sessions end, and a <c>UserManager</c> save that read the user before cannot undo the lock.
    /// </summary>
    Task<bool> TryLockAsync(Guid userId, DateTime now, CancellationToken ct);

    /// <summary>Unlocks the user, saved at once; false when there is no such user or it is not locked.</summary>
    Task<bool> TryUnlockAsync(Guid userId, CancellationToken ct);

    /// <summary>Deletes the user with its roles and access tokens, saved at once; false when there is no such user.</summary>
    Task<bool> TryDeleteAsync(Guid userId, CancellationToken ct);

    /// <summary>Every user, by email (Users page).</summary>
    Task<IReadOnlyList<User>> ListAsync(CancellationToken ct);

    /// <summary>Ids of the users with the installation-wide role.</summary>
    Task<IReadOnlySet<Guid>> ListIdsWithRoleAsync(string role, CancellationToken ct);

    /// <summary>
    /// Gives a user the installation-wide role. Tracked only: the next save writes it with the other changes, which
    /// <c>UserManager.AddToRoleAsync</c> (a save of its own) cannot do.
    /// </summary>
    Task AddToRoleAsync(Guid userId, string role, CancellationToken ct);

    /// <summary>Takes the installation-wide role away; tracked only, like <see cref="AddToRoleAsync"/>.</summary>
    Task RemoveFromRoleAsync(Guid userId, string role, CancellationToken ct);

    /// <summary>True when the user has the installation-wide role (one of <c>Roles</c>).</summary>
    Task<bool> HasRoleAsync(Guid userId, string role, CancellationToken ct);

    /// <summary>Email of each user id that exists (owners in the access token admin list).</summary>
    Task<IReadOnlyDictionary<Guid, string?>> ListEmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}
