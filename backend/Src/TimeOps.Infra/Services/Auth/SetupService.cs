using FluentResults;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Auth;

/// <summary>First-run setup. Users go through <see cref="UserManager{TUser}"/> (Identity's store), never AppDbContext.</summary>
public sealed class SetupService(
    UserManager<User> users,
    IUserClaimsPrincipalFactory<User> principals,
    IValidator<SetupRequest> validator,
    SetupLock setupLock,
    TimeProvider time) : ISetupService
{
    public async Task<SetupStatusResponse> GetStatusAsync(CancellationToken ct) =>
        new(!await users.Users.AnyAsync(ct));

    public async Task<Result<SignInGrant>> CompleteAsync(SetupRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        using var _ = await setupLock.AcquireAsync(ct);
        if (await users.Users.AnyAsync(ct)) return AuthErrors.SetupCompleted;

        var user = new User(request.Email, time.GetUtcNow().UtcDateTime);
        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded) return AuthErrors.PasswordRejected(created.Errors);

        var granted = await users.AddToRoleAsync(user, Roles.SystemAdmin);
        if (!granted.Succeeded)
            throw new InvalidOperationException($"Granting '{Roles.SystemAdmin}' failed: {string.Join("; ", granted.Errors.Select(e => e.Code))}");

        return new SignInGrant(await principals.CreateAsync(user), IsPersistent: false, user.ToResponse([Roles.SystemAdmin]));
    }
}
