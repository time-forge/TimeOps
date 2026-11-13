using FluentResults;
using TimeOps.Contracts.Credentials;

namespace TimeOps.Application.Features.Credentials;

/// <summary>
/// The workspace credential library: named credentials (and the TimeOps key) that servers, repositories and later
/// registries pick. Private credentials (entered inline for one server) are not part of it. Changes are audited.
/// </summary>
public interface ICredentialService
{
    Task<Result<IReadOnlyList<CredentialResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<CredentialResponse>> GetAsync(Guid workspaceId, Guid credentialId, CancellationToken ct);

    Task<Result<CredentialResponse>> CreateAsync(Guid workspaceId, CreateCredentialRequest request, CancellationToken ct);

    Task<Result<CredentialResponse>> UpdateAsync(Guid workspaceId, Guid credentialId, UpdateCredentialRequest request, CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid credentialId, CancellationToken ct);
}
