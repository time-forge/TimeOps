using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Auth;

public static class AuthMappings
{
    public static CurrentUserResponse ToResponse(this User user, IEnumerable<string> roles, bool twoFactorSetupRequired) =>
        new(user.Id, user.Email!, roles.Order(StringComparer.Ordinal).ToList(), user.CreatedAt, twoFactorSetupRequired);
}
