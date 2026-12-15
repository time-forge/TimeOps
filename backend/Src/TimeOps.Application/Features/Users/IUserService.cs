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
}
