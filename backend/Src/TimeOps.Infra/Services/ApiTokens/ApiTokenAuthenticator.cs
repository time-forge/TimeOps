using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Features.ApiTokens;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.ApiTokens;

/// <summary>
/// Hash → token → active? → user exists and is not locked by a system admin → roles. The token value is never logged or stored. Failed-login lockout does
/// not refuse a token: anyone who knows the email can trigger it, and a token is a separate credential.
/// </summary>
public sealed class ApiTokenAuthenticator(IApiTokenRepository tokens, UserManager<User> users, TimeProvider time) : IApiTokenAuthenticator
{
    public async Task<TokenIdentity?> AuthenticateAsync(string token, CancellationToken ct)
    {
        if (!ApiTokenValues.IsWellFormed(token)) return null;
        var stored = await tokens.FindByHashAsync(ApiTokenValues.Hash(token), ct);
        var now = time.GetUtcNow().UtcDateTime;
        if (stored is null || !stored.IsActive(now)) return null;

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null || user.IsLocked) return null;
        var roles = (await users.GetRolesAsync(user)).ToList();

        if (stored.RecordUse(now)) await tokens.SaveChangesAsync(ct);
        return new TokenIdentity(user.Id, user.Email ?? user.Id.ToString(), roles, stored.Id, stored.Scopes, stored.AllWorkspaces,
            stored.Workspaces.Select(w => w.WorkspaceId).ToList());
    }
}
