using FluentResults;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Servers;

/// <summary>The workspace's generated SSH key ("TimeOps key"), created on first use.</summary>
public interface IWorkspaceKeyService
{
    /// <summary>Public key, fingerprint and the command to install it on a server; creates the key when missing.</summary>
    Task<Result<WorkspaceSshKeyResponse>> GetAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>For other server services: the tracked credential, added (not saved) when missing.</summary>
    Task<Credential> GetOrAddCredentialAsync(Guid workspaceId, CancellationToken ct);
}
