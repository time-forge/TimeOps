using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.DomainNames;
using TimeOps.Domains.Repositories;
using DomainCertStatus = TimeOps.Domains.Entities.DomainCertStatus;

namespace TimeOps.Infra.Services.DomainNames;

/// <summary>
/// <see cref="IDomainListService"/>: Docker application domains now (spec 2026-12-06-certificates-design "C1", Domains page);
/// cluster domains join this list when they exist.
/// </summary>
public sealed class DomainListService(
    IWorkspaceRepository workspaces,
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IValidator<DomainListRequest> validator,
    TimeProvider time) : IDomainListService
{
    public async Task<Result<PagedResponse<DomainListItemResponse>>> ListAsync(Guid workspaceId, DomainListRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim().ToLowerInvariant();
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy;
        var certStatus = request.ParsedCertStatus is { } parsed ? Enum.Parse<DomainCertStatus>(parsed.ToString()) : (DomainCertStatus?)null;
        var now = time.GetUtcNow().UtcDateTime;
        DateTime? expiresBefore = request.ExpiringWithinDays is { } days ? now.AddDays(days) : null;

        var (items, total) = await apps.ListDomainsAsync(workspaceId,
            new DockerDomainFilter(search, certStatus, expiresBefore, sortBy, request.SortDesc ?? false,
                RenewOverdueAt: request.RenewalOverdue == true ? now : null), (page - 1) * pageSize, pageSize, ct);
        var hostNames = (await hosts.ListAsync(workspaceId, ct)).ToDictionary(h => h.Id, h => h.Name);
        return new PagedResponse<DomainListItemResponse>(
            items.Select(i => i.Domain.ToListItem(i.AppName, hostNames.GetValueOrDefault(i.Domain.DockerHostId, string.Empty), now)).ToList(),
            total, page, pageSize);
    }
}
