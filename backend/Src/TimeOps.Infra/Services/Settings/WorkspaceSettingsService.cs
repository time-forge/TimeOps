using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Settings;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Settings;

/// <summary>Settings sections of a workspace (spec 2026-12-08-settings-table-design).</summary>
public sealed class WorkspaceSettingsService(
    ISettingValueService values,
    IWorkspaceRepository workspaces,
    IWorkspaceAccessService access,
    IValidator<UpdateNavigationSettingsRequest> navigationValidator) : IWorkspaceSettingsService
{
    public async Task<Result<NavigationSettingsResponse>> GetNavigationAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        return ToResponse(await values.GetAsync(SettingSections.Navigation, workspaceId, ct));
    }

    public async Task<Result<NavigationSettingsResponse>> UpdateNavigationAsync(Guid workspaceId, UpdateNavigationSettingsRequest request,
        string actor, CancellationToken ct)
    {
        var validation = await navigationValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        if (await access.GetRoleAsync(workspaceId, ct) != WorkspaceRoles.Admin) return WorkspaceErrors.AdminRequired;
        var saved = await values.SaveAsync(SettingSections.Navigation, workspaceId, new NavigationSettings(request.RuntimeMode),
            request.ChangeToken, actor, ct);
        return saved.Map(ToResponse);
    }

    private static NavigationSettingsResponse ToResponse(StoredSetting<NavigationSettings> stored) =>
        new(stored.Value.RuntimeMode, stored.ChangeToken);
}
