using FluentResults;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth;

/// <summary>
/// Who must use two-factor authentication (docs/security.md SEC-22). The host asks <see cref="IsSetupMissingAsync"/> before
/// every request and hub call of a session; access tokens are not affected.
/// </summary>
public interface ITwoFactorRequirementService
{
    Task<Result<TwoFactorRequirementResponse>> GetAsync(CancellationToken ct);

    /// <summary>
    /// Counts from everyone's next request; closes the terminals of those who have to set it up first. The host lets only
    /// system admins call it. 409 <c>AUTH_TWO_FACTOR_OWN_FIRST</c> when it would concern someone and the caller has none;
    /// 409 <c>CONCURRENCY_CONFLICT</c> for an old change token. Audited.
    /// </summary>
    Task<Result<TwoFactorRequirementResponse>> UpdateAsync(UpdateTwoFactorRequirementRequest request, CancellationToken ct);

    /// <summary>This user must use two-factor authentication, whether it is on or not.</summary>
    Task<bool> IsRequiredAsync(Guid userId, CancellationToken ct);

    /// <summary>It is required for this user and not on: they may only set it up.</summary>
    Task<bool> IsSetupMissingAsync(Guid userId, CancellationToken ct);
}
