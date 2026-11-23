using FluentResults;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth;

/// <summary>
/// Recovery for a user who cannot sign in (forgotten password, locked out), run from the host's command line
/// (<c>TimeOps.Api reset-password</c>). Never mapped to an endpoint: access to the host is the authorization.
/// </summary>
public interface IAccountRecoveryService
{
    /// <summary>
    /// Sets a new password (Identity's password rules), clears the lockout and changes the security stamp, so the
    /// user's existing sessions end at their next validation. 404 <c>AUTH_USER_NOT_FOUND</c> for an unknown email.
    /// </summary>
    Task<Result> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct);
}
