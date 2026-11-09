using FluentResults;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Features.Auth;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Auth;

/// <summary>Sign-in use cases over <see cref="UserManager{TUser}"/>. Never logs passwords.</summary>
public sealed class AuthService(UserManager<User> users) : IAuthService
{
    public async Task<Result<CurrentUserResponse>> GetCurrentUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AuthErrors.SessionExpired;
        return user.ToResponse(await users.GetRolesAsync(user));
    }
}
