using TimeOps.Domains.Entities;

namespace TimeOps.Domains.Repositories;

/// <summary>Authenticator keys and recovery codes of users (installation-level: a user id instead of a workspace id).</summary>
public interface ITwoFactorRepository
{
    /// <summary>Tracked; null when the user never started a setup.</summary>
    Task<UserTwoFactor?> FindAsync(Guid userId, CancellationToken ct);

    Task AddAsync(UserTwoFactor twoFactor, CancellationToken ct);

    /// <summary>
    /// Marks the step of a code as used, saved at once; false when it or a later one was used already. Of two requests
    /// with the same code only one gets true.
    /// </summary>
    Task<bool> TryUseStepAsync(Guid userId, long step, CancellationToken ct);

    /// <summary>Marks a recovery code as used, saved at once; false when it is unknown or used already.</summary>
    Task<bool> TryUseRecoveryCodeAsync(Guid userId, string codeHash, DateTime now, CancellationToken ct);

    Task<int> CountUnusedRecoveryCodesAsync(Guid userId, CancellationToken ct);

    /// <summary>Replaces every recovery code, used or not. Tracked only: the next save writes it with the other changes.</summary>
    Task ReplaceRecoveryCodesAsync(Guid userId, IReadOnlyCollection<string> codeHashes, CancellationToken ct);

    /// <summary>Removes the key and the recovery codes; tracked only, like <see cref="ReplaceRecoveryCodesAsync"/>.</summary>
    Task RemoveAsync(Guid userId, CancellationToken ct);

    Task SaveChangesAsync(CancellationToken ct);
}
