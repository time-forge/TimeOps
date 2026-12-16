using FluentResults;
using TimeOps.Contracts.RolePermissions;

namespace TimeOps.Application.Features.RolePermissions;

/// <summary>
/// The roles of the installation, the same in every workspace. System roles are listed but never deleted
/// (409 <c>ROLE_IS_SYSTEM</c>). The host lets only system admins call it. Every change is audited.
/// </summary>
public interface IRoleService
{
    /// <summary>System roles first, then the others by name.</summary>
    Task<Result<IReadOnlyList<RoleResponse>>> ListAsync(CancellationToken ct);

    Task<Result<RoleResponse>> GetAsync(Guid roleId, CancellationToken ct);

    /// <summary>The name never changes afterwards. Without permissions: its users may only read until some are granted (<see cref="IRolePermissionService"/>).</summary>
    Task<Result<RoleResponse>> CreateAsync(CreateRoleRequest request, CancellationToken ct);

    /// <summary>409 <c>ROLE_IN_USE</c> while a user holds it: nobody loses access silently.</summary>
    Task<Result> DeleteAsync(Guid roleId, CancellationToken ct);
}
