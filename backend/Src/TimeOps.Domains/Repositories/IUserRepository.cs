namespace TimeOps.Domains.Repositories;

/// <summary>
/// Queries on users that <c>UserManager&lt;User&gt;</c> does not offer. Writes and lookups go through UserManager;
/// this port only answers what it cannot (installation-level: no workspace id).
/// </summary>
public interface IUserRepository
{
    /// <summary>True once any user exists (first-run setup is done).</summary>
    Task<bool> AnyAsync(CancellationToken ct);

    /// <summary>True when the user has the installation-wide role (one of <c>Roles</c>).</summary>
    Task<bool> HasRoleAsync(Guid userId, string role, CancellationToken ct);

    /// <summary>Email of each user id that exists (owners in the access token admin list).</summary>
    Task<IReadOnlyDictionary<Guid, string?>> ListEmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}
