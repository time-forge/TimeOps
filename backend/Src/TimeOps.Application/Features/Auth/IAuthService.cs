using FluentResults;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth;

/// <summary>Sign-in use cases. The host owns the cookie; services only check credentials and build the principal.</summary>
public interface IAuthService
{
    Task<Result<CurrentUserResponse>> GetCurrentUserAsync(Guid userId, CancellationToken ct);
}
