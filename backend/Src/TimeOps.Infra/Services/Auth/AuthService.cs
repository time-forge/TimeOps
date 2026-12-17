using FluentResults;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Services;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Auth;

/// <summary>Sign-in use cases over <see cref="UserManager{TUser}"/>. Never logs passwords.</summary>
public sealed class AuthService(
    UserManager<User> users,
    IUserRepository userRepository,
    IUserClaimsPrincipalFactory<User> principals,
    IValidator<LoginRequest> loginValidator,
    IValidator<ChangePasswordRequest> changePasswordValidator,
    ITwoFactorService twoFactor,
    ITwoFactorRequirementService requirement,
    LoginLock loginLock,
    IAuditService audit) : IAuthService
{
    public async Task<Result<SignInGrant>> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var validation = await loginValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        // One check at a time, reading the user inside the lock so failure counts never race (see LoginLock).
        using var _ = await loginLock.AcquireAsync(ct);

        // Lookup is case-insensitive through the normalized email.
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) return AuthErrors.InvalidCredentials;
        if (await users.IsLockedOutAsync(user)) return AuthErrors.LockedOut;

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.CountFailureAsync(user);
            return AuthErrors.InvalidCredentials;
        }
        if (user.IsLocked) return AuthErrors.AccountLocked;

        if (user.TwoFactorEnabled)
        {
            // The right password alone never clears the failures below: whoever has it could guess codes without end.
            var second = await twoFactor.CheckAsync(user, request.Code, request.RecoveryCode, ct);
            if (second == SecondFactorResult.Missing) return AuthErrors.TwoFactorRequired;
            if (second == SecondFactorResult.Wrong)
            {
                await users.CountFailureAsync(user);
                return AuthErrors.TwoFactorInvalid;
            }
        }

        await users.ResetAccessFailedCountAsync(user);
        var roles = await users.GetRolesAsync(user);
        return new SignInGrant(await principals.CreateAsync(user), request.RememberMe,
            user.ToResponse(roles, await requirement.IsSetupMissingAsync(user.Id, ct)));
    }

    public async Task<Result<SignInGrant>> ChangePasswordAsync(
        Guid userId, ChangePasswordRequest request, bool isPersistent, CancellationToken ct)
    {
        var validation = await changePasswordValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        // Same lock and lockout as sign-in: a stolen session must not be a way to guess the password.
        using var _ = await loginLock.AcquireAsync(ct);

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AuthErrors.SessionExpired;
        if (await users.IsLockedOutAsync(user)) return AuthErrors.LockedOut;
        if (!await users.CheckPasswordAsync(user, request.CurrentPassword))
        {
            await users.CountFailureAsync(user);
            return AuthErrors.WrongPassword;
        }

        // Identity checks its password rules, hashes, changes the security stamp and saves.
        var changed = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!changed.Succeeded) return AuthErrors.Rejected(changed.Errors, nameof(ChangePasswordRequest.NewPassword));
        // No code was asked for, so the failures of a user with two-factor stay (see LoginAsync).
        if (!user.TwoFactorEnabled) await users.ResetAccessFailedCountAsync(user);

        await audit.RecordAsync(AuthAudit.PasswordChanged(user), ct);
        var roles = await users.GetRolesAsync(user);
        return new SignInGrant(await principals.CreateAsync(user), isPersistent,
            user.ToResponse(roles, await requirement.IsSetupMissingAsync(user.Id, ct)));
    }

    public Task<bool> IsActiveAsync(Guid userId, CancellationToken ct) => userRepository.IsActiveAsync(userId, ct);

    public async Task<Result<CurrentUserResponse>> GetCurrentUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AuthErrors.SessionExpired;
        return user.ToResponse(await users.GetRolesAsync(user), await requirement.IsSetupMissingAsync(userId, ct));
    }
}
