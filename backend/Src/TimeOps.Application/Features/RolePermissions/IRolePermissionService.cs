using FluentResults;
using TimeOps.Contracts.RolePermissions;

namespace TimeOps.Application.Features.RolePermissions;

/// <summary>
/// What the role <c>user</c> may do, the same in every workspace. The admin roles hold every permission in code and cannot
/// be changed. The host lets only system admins call it.
/// </summary>
public interface IRolePermissionService
{
    Task<Result<RolePermissionsResponse>> GetAsync(CancellationToken ct);

    /// <summary>
    /// Replaces the permissions; they count from the next request. Taking <c>terminal.use</c> away closes the open terminals
    /// of everyone with the role. 409 <c>ROLE_PERMISSIONS_CHANGED</c> when someone else saved at the same moment. Audited.
    /// </summary>
    Task<Result<RolePermissionsResponse>> UpdateAsync(UpdateRolePermissionsRequest request, CancellationToken ct);
}
