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
    IRoleRepository roles,
    ITerminalService terminals,
    IAuditService audit,
    IValidator<UpdateRolePermissionsRequest> validator) : IRolePermissionService
{
    public async Task<Result<RolePermissionsResponse>> GetAsync(Guid roleId, CancellationToken ct)
    {
        var role = await roles.FindAsync(roleId, ct);
        if (role is null) return RoleErrors.NotFound(roleId);
        return ToResponse(role.HoldsEveryPermission ? Permissions.All : await permissions.ListAsync(roleId, ct));
    }

    public async Task<Result<RolePermissionsResponse>> UpdateAsync(Guid roleId, UpdateRolePermissionsRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var role = await roles.FindAsync(roleId, ct);
        if (role is null) return RoleErrors.NotFound(roleId);
        if (role.HoldsEveryPermission) return RoleErrors.PermissionsFixed(role.Name!);
        var current = await permissions.ListAsync(roleId, ct);
        var granted = request.Permissions.Except(current).Order(StringComparer.Ordinal).ToList();
        var removed = current.Except(request.Permissions).Order(StringComparer.Ordinal).ToList();
        if (granted.Count == 0 && removed.Count == 0) return ToResponse(current);

        if (!await permissions.TryChangeAsync(roleId, granted, removed, ct)) return RoleErrors.PermissionsChanged;

        await audit.RecordAsync(RoleAudit.PermissionsUpdated(role, granted, removed), CancellationToken.None);
        // Permissions are checked when a terminal opens: an open one must not outlive them.
        if (removed.Contains(Permissions.Terminal.Use)) await CloseTerminalsAsync(roleId);
        return ToResponse(request.Permissions);
    }

    /// <summary>Every terminal of a user with the role, as a change of their own roles does. Saved already: not cancelled.</summary>
    private async Task CloseTerminalsAsync(Guid roleId)
    {
        foreach (var userId in await roles.ListMemberIdsAsync(roleId, CancellationToken.None))
            await terminals.CloseAllForUserAsync(userId);
    }

    /// <summary>In the order of the catalog; a stored value the code no longer knows is left out.</summary>
    private static RolePermissionsResponse ToResponse(IEnumerable<string> held) =>
        new(Permissions.All.Intersect(held).ToList(), Permissions.All);
}
