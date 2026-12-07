using FluentResults;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.DomainNames;

namespace TimeOps.Application.Features.DomainNames;

/// <summary>The workspace's Domains page: every domain of every runtime, with its certificate (read-only).</summary>
public interface IDomainListService
{
    Task<Result<PagedResponse<DomainListItemResponse>>> ListAsync(Guid workspaceId, DomainListRequest request, CancellationToken ct);
}
