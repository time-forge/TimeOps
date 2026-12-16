using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.RolePermissions;
using TimeOps.Application.Features.Terminal;
using TimeOps.Application.Services;
using TimeOps.Contracts.RolePermissions;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.RolePermissions;

public sealed class RolePermissionService(
    IRolePermissionRepository permissions,
    IWorkspaceMemberRepository members,
    ITerminalService terminals,
    IAuditService audit,
    IValidator<UpdateRolePermissionsRequest> validator) : IRolePermissionService
{
    /// <summary>The only role whose permissions are data.</summary>
    private const string Role = WorkspaceRoles.User;

    public async Task<Result<RolePermissionsResponse>> GetAsync(CancellationToken ct) =>
        ToResponse(await permissions.ListAsync(WorkspaceRoles.IdOf(Role), ct));

    public async Task<Result<RolePermissionsResponse>> UpdateAsync(UpdateRolePermissionsRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var roleId = WorkspaceRoles.IdOf(Role);
        var current = await permissions.ListAsync(roleId, ct);
        var granted = request.Permissions.Except(current).Order(StringComparer.Ordinal).ToList();
        var removed = current.Except(request.Permissions).Order(StringComparer.Ordinal).ToList();
        if (granted.Count == 0 && removed.Count == 0) return ToResponse(current);

        if (!await permissions.TryChangeAsync(roleId, granted, removed, ct)) return RoleErrors.PermissionsChanged;

        await audit.RecordAsync(RoleAudit.PermissionsUpdated(Role, granted, removed), CancellationToken.None);
        // Permissions are checked when a terminal opens: an open one must not outlive them.
        if (removed.Contains(Permissions.Terminal.Use)) await CloseTerminalsAsync();
        return ToResponse(request.Permissions);
    }

    /// <summary>Every terminal of a user with the role, as a change of their own roles does. Saved already: not cancelled.</summary>
    private async Task CloseTerminalsAsync()
    {
        var all = await members.ListAllAsync(CancellationToken.None);
        foreach (var userId in all.Where(m => m.Role == Role).Select(m => m.UserId).Distinct())
            await terminals.CloseAllForUserAsync(userId);
    }

    /// <summary>In the order of the catalog; a stored value the code no longer knows is left out.</summary>
    private static RolePermissionsResponse ToResponse(IEnumerable<string> held) =>
        new(Permissions.All.Intersect(held).ToList(), Permissions.All);
}
