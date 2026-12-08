using FluentResults;
using TimeOps.Contracts.Settings;

namespace TimeOps.Application.Features.Settings;

/// <summary>Settings sections of a workspace that people edit (Settings page): one pair of methods per section.</summary>
public interface IWorkspaceSettingsService
{
    Task<Result<NavigationSettingsResponse>> GetNavigationAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<NavigationSettingsResponse>> UpdateNavigationAsync(Guid workspaceId, UpdateNavigationSettingsRequest request, string actor,
        CancellationToken ct);
}
