using FluentResults;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Services;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Auth;

/// <summary>
/// Password reset from the host's command line. The password goes through Identity's validators and hasher; the entity
/// sets it with the lockout cleared and a new security stamp, saved in one update. The password is never logged.
/// </summary>
public sealed class AccountRecoveryService(
    UserManager<User> users,
    IValidator<ResetPasswordRequest> validator,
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

        user.ResetPassword(users.PasswordHasher.HashPassword(user, request.Password));
        var saved = await users.UpdateAsync(user);
        if (!saved.Succeeded)
            throw new InvalidOperationException($"Saving the reset password failed: {string.Join("; ", saved.Errors.Select(e => e.Code))}");

        await audit.RecordAsync(AuthAudit.PasswordReset(user), ct);
        return Result.Ok();
    }
}
