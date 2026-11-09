using FluentResults;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Auth;

/// <summary>Sign-in use cases over <see cref="UserManager{TUser}"/>. Never logs passwords.</summary>
public sealed class AuthService(
    UserManager<User> users,
    IUserClaimsPrincipalFactory<User> principals,
    IValidator<LoginRequest> loginValidator,
    LoginLock loginLock) : IAuthService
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
            // Counts towards lockout; the next attempt (even with the right password) reports the lock.
            var counted = await users.AccessFailedAsync(user);
            if (!counted.Succeeded)
                throw new InvalidOperationException(
                    $"Recording a failed sign-in failed: {string.Join("; ", counted.Errors.Select(e => e.Code))}");
            return AuthErrors.InvalidCredentials;
        }

        await users.ResetAccessFailedCountAsync(user);
        var roles = await users.GetRolesAsync(user);
        return new SignInGrant(await principals.CreateAsync(user), request.RememberMe, user.ToResponse(roles));
    }

    public async Task<Result<CurrentUserResponse>> GetCurrentUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AuthErrors.SessionExpired;
        return user.ToResponse(await users.GetRolesAsync(user));
    }
}
