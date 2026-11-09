using FluentResults;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth;

/// <summary>Sign-in use cases. The host owns the cookie; services only check credentials and build the principal.</summary>
public interface IAuthService
{
    /// <summary>
    /// 401 <c>AUTH_INVALID_CREDENTIALS</c> for an unknown email or a wrong password (same answer), 403
    /// <c>AUTH_LOCKED_OUT</c> after 5 failures (5 minutes), even with the right password.
    /// </summary>
    Task<Result<SignInGrant>> LoginAsync(LoginRequest request, CancellationToken ct);

    Task<Result<CurrentUserResponse>> GetCurrentUserAsync(Guid userId, CancellationToken ct);
}
