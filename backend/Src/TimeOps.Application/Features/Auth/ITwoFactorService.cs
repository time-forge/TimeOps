using FluentResults;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Auth;

public enum SecondFactorResult
{
    Accepted,

    /// <summary>Neither a code nor a recovery code was given.</summary>
    Missing,
    Wrong,
}

/// <summary>Two-factor is on: the grant renews the caller's session, the codes are shown once.</summary>
public sealed record TwoFactorEnabled(SignInGrant Grant, RecoveryCodesResponse Codes);

/// <summary>
/// Two-factor authentication of the signed-in user (docs/security.md SEC-22). A wrong password answers 400
/// <c>AUTH_WRONG_PASSWORD</c>, a missing or wrong code 400 <c>AUTH_WRONG_CODE</c>; both count towards the same lockout as
/// sign-in (403 <c>AUTH_LOCKED_OUT</c>). Keys and codes are never logged.
/// </summary>
public interface ITwoFactorService
{
    Task<Result<TwoFactorStatusResponse>> GetStatusAsync(Guid userId, CancellationToken ct);

    /// <summary>A new key, valid for 10 minutes. Nothing changes at sign-in until <see cref="EnableAsync"/>.</summary>
    Task<Result<TwoFactorSetupResponse>> BeginSetupAsync(Guid userId, ConfirmTwoFactorRequest request, CancellationToken ct);

    /// <summary>
    /// The first right code turns two-factor on (or moves it to the new key), replaces the recovery codes and ends the other
    /// sessions. 409 <c>AUTH_TWO_FACTOR_SETUP_EXPIRED</c> without a setup of the last 10 minutes.
    /// </summary>
    Task<Result<TwoFactorEnabled>> EnableAsync(Guid userId, EnableTwoFactorRequest request, bool isPersistent, CancellationToken ct);

    /// <summary>409 <c>AUTH_TWO_FACTOR_OFF</c> while two-factor is off.</summary>
    Task<Result<RecoveryCodesResponse>> ReplaceRecoveryCodesAsync(Guid userId, ConfirmTwoFactorRequest request, CancellationToken ct);

    /// <summary>
    /// Turns two-factor off, removes the key and the codes and ends the other sessions. 409 <c>AUTH_TWO_FACTOR_MANDATORY</c>
    /// while it is required for the user.
    /// </summary>
    Task<Result<SignInGrant>> DisableAsync(Guid userId, ConfirmTwoFactorRequest request, bool isPersistent, CancellationToken ct);

    /// <summary>
    /// For a user who lost phone and recovery codes; the host lets only system admins call it. Removes the key and the codes
    /// and ends the user's sessions; the password stays. Nothing happens while two-factor is off. 409
    /// <c>USER_OWN_TWO_FACTOR</c> for the caller, 404 <c>USER_NOT_FOUND</c>. Audited.
    /// </summary>
    Task<Result> ResetAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Checks and uses up a code of a user whose two-factor is on. The caller holds the sign-in lock, has checked the
    /// password, and counts <see cref="SecondFactorResult.Wrong"/> as a failure.
    /// </summary>
    Task<SecondFactorResult> CheckAsync(User user, string? code, string? recoveryCode, CancellationToken ct);
}
