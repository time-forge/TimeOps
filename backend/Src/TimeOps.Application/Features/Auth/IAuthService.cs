using FluentResults;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth;

/// <summary>Sign-in use cases. The host owns the cookie; services only check credentials and build the principal.</summary>
public interface IAuthService
{
    /// <summary>
    /// 401 <c>AUTH_INVALID_CREDENTIALS</c> for an unknown email or a wrong password (same answer), 403
    /// <c>AUTH_LOCKED_OUT</c> after 5 failures (5 minutes), even with the right password, and 403
    /// <c>AUTH_ACCOUNT_LOCKED</c> for the right password of a user a system admin locked. With two-factor on, the right
    /// password without a code answers 401 <c>AUTH_TWO_FACTOR_REQUIRED</c> (the caller sends the request again with one), a
    /// wrong code 401 <c>AUTH_TWO_FACTOR_INVALID</c>, which counts as a failure.
    /// </summary>
    Task<Result<SignInGrant>> LoginAsync(LoginRequest request, CancellationToken ct);

    /// <summary>
    /// Changes the user's own password (Identity's rules) and the security stamp, so every other session ends at its next
    /// validation; the grant renews the caller's. 400 <c>AUTH_WRONG_PASSWORD</c> for a wrong current password, which
    /// counts towards the same lockout as sign-in (403 <c>AUTH_LOCKED_OUT</c>). Access tokens stay valid.
    /// </summary>
    Task<Result<SignInGrant>> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, bool isPersistent, CancellationToken ct);

    /// <summary>The user still exists and no system admin locked it. The host asks before it accepts a session.</summary>
    Task<bool> IsActiveAsync(Guid userId, CancellationToken ct);

    Task<Result<CurrentUserResponse>> GetCurrentUserAsync(Guid userId, CancellationToken ct);
}
