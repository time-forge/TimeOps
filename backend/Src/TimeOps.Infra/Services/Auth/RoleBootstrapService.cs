using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Auth;

public sealed class RoleBootstrapService(RoleManager<Role> roles) : IRoleBootstrapService
{
    public async Task EnsureRolesAsync(CancellationToken ct)
    {
        foreach (var name in Roles.All)
        {
            ct.ThrowIfCancellationRequested();
            if (await roles.RoleExistsAsync(name)) continue;

            var result = await roles.CreateAsync(new Role(name));
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Seeding role '{name}' failed: {string.Join("; ", result.Errors.Select(e => e.Code))}");
        }
    }
}
