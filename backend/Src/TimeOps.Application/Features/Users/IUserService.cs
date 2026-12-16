using FluentResults;
using TimeOps.Contracts.Users;

namespace TimeOps.Application.Features.Users;

/// <summary>Users of the installation and their roles. The host lets only system admins call it.</summary>
public interface IUserService
{
    /// <summary>Every user, by email.</summary>
    Task<Result<IReadOnlyList<UserResponse>>> ListAsync(CancellationToken ct);

    /// <summary>The user, its roles and nothing else, in one save. Audited; the password is never recorded.</summary>
    Task<Result<UserResponse>> CreateAsync(CreateUserRequest request, CancellationToken ct);

    /// <summary>
    /// Replaces the user's roles, in one save; they count from the user's next request. 409 <c>USER_OWN_ROLES</c> for the
    /// caller's own. Audited.
    /// </summary>
    Task<Result<UserResponse>> UpdateRolesAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken ct);

    /// <summary>
    /// Refuses the user's sign-in, sessions and access tokens from the next request until unlocked; roles and tokens are
    /// kept. Nothing happens when it is locked already. 409 <c>USER_OWN_ACCOUNT</c> for the caller. Audited.
    /// </summary>
    Task<Result> LockAsync(Guid userId, CancellationToken ct);

    /// <summary>Lets a locked user sign in again. Nothing happens when it is not locked. Audited.</summary>
    Task<Result> UnlockAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Deletes the user with its roles and access tokens; history keeps its name. 409 <c>USER_OWN_ACCOUNT</c> for the
    /// caller. Audited.
    /// </summary>
    Task<Result> DeleteAsync(Guid userId, CancellationToken ct);
}
