using FluentResults;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ApiTokens;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Services;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Auth;

/// <summary>
/// Password reset from the host's command line. The password goes through Identity's validators and hasher; the entity
/// sets it with the lockout cleared, two-factor off and a new security stamp, saved in one update together with the removal of
/// the authenticator key and the revocation of every access token of the user (a reset means the account may be compromised). The password is never logged.
/// </summary>
public sealed class AccountRecoveryService(
    UserManager<User> users,
    IValidator<ResetPasswordRequest> validator,
    IApiTokenRepository tokens,
    ITwoFactorRepository twoFactors,
    TimeProvider time,
    IAuditService audit) : IAccountRecoveryService
{
    public async Task<Result> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var email = request.Email.Trim();
        var user = await users.FindByEmailAsync(email);
        if (user is null) return AuthErrors.UserNotFound(email);

        var rejections = new List<IdentityError>();
        foreach (var rule in users.PasswordValidators)
        {
            var checkedPassword = await rule.ValidateAsync(users, user, request.Password);
            if (!checkedPassword.Succeeded) rejections.AddRange(checkedPassword.Errors);
        }
        if (rejections.Count > 0) return AuthErrors.Rejected(rejections);

        var hadTwoFactor = user.TwoFactorEnabled;
        user.ResetPassword(users.PasswordHasher.HashPassword(user, request.Password));
        // Changed on the same DbContext before Identity saves the user: one SaveChanges persists everything.
        await twoFactors.RemoveAsync(user.Id, ct);
        var revoked = await tokens.ListUnrevokedForUserAsync(user.Id, ct);
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var token in revoked) token.Revoke(now);
        var saved = await users.UpdateAsync(user);
        if (!saved.Succeeded)
            throw new InvalidOperationException($"Saving the reset password failed: {string.Join("; ", saved.Errors.Select(e => e.Code))}");

        await audit.RecordAsync(AuthAudit.PasswordReset(user), ct);
        if (hadTwoFactor) await audit.RecordAsync(AuthAudit.TwoFactorDisabled(user), ct);
        if (revoked.Count > 0) await audit.RecordAsync(ApiTokenAudit.RevokedAll(user, revoked.Count), ct);
        return Result.Ok();
    }
}
