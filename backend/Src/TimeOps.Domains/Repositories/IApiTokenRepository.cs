using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Personal access tokens. Installation-level (like <see cref="IUserRepository"/>): methods take a user id, not a
/// workspace id. Workspaces are always loaded with the token.
/// </summary>
public interface IApiTokenRepository : IRepository<ApiToken>
{
    /// <summary>Tracked (authentication records the use); null when no token has this hash.</summary>
    Task<ApiToken?> FindByHashAsync(string tokenHash, CancellationToken ct);

    /// <summary>Tracked; any user's token (system admin revoke).</summary>
    Task<ApiToken?> FindAsync(Guid tokenId, CancellationToken ct);

    /// <summary>Tracked; null when missing or owned by another user.</summary>
    Task<ApiToken?> FindForUserAsync(Guid userId, Guid tokenId, CancellationToken ct);

    /// <summary>The user's tokens, newest first.</summary>
    Task<IReadOnlyList<ApiToken>> ListForUserAsync(Guid userId, CancellationToken ct);

    /// <summary>Every user's tokens, newest first (system admin).</summary>
    Task<IReadOnlyList<ApiToken>> ListAllAsync(CancellationToken ct);

    /// <summary>Tracked: the user's tokens not revoked yet (a password reset revokes each).</summary>
    Task<IReadOnlyList<ApiToken>> ListUnrevokedForUserAsync(Guid userId, CancellationToken ct);

    /// <summary>Tokens not revoked and not expired at <paramref name="now"/>.</summary>
    Task<int> CountActiveForUserAsync(Guid userId, DateTime now, CancellationToken ct);

    /// <summary>True when an active token of the user has exactly this name (compared trimmed, case-sensitive).</summary>
    Task<bool> NameExistsAsync(Guid userId, string name, DateTime now, CancellationToken ct);
}
