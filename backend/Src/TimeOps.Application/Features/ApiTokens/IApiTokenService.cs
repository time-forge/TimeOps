using FluentResults;
using TimeOps.Contracts.ApiTokens;

namespace TimeOps.Application.Features.ApiTokens;

/// <summary>Personal access tokens: a user's own (create, list, revoke) and every user's (system admin).</summary>
public interface IApiTokenService
{
    Task<Result<IReadOnlyList<ApiTokenResponse>>> ListMineAsync(Guid userId, CancellationToken ct);

    /// <summary>The only call that returns the token's value.</summary>
    Task<Result<CreatedApiTokenResponse>> CreateAsync(Guid userId, CreateApiTokenRequest request, CancellationToken ct);

    /// <summary>Idempotent: revoking a revoked token succeeds.</summary>
    Task<Result> RevokeMineAsync(Guid userId, Guid tokenId, CancellationToken ct);

    Task<Result<IReadOnlyList<ApiTokenResponse>>> ListAllAsync(CancellationToken ct);

    Task<Result> RevokeAsync(Guid tokenId, CancellationToken ct);
}
