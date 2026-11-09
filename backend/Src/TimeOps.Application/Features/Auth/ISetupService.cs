using FluentResults;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth;

/// <summary>First-run setup: creates the first user while none exists.</summary>
public interface ISetupService
{
    Task<SetupStatusResponse> GetStatusAsync(CancellationToken ct);

    /// <summary>Creates the first user with role <c>system admin</c>; 409 <c>AUTH_SETUP_COMPLETED</c> once a user exists.</summary>
    Task<Result<SignInGrant>> CompleteAsync(SetupRequest request, CancellationToken ct);
}
