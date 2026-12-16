using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.RolePermissions;
using TimeOps.Application.Services;
using TimeOps.Contracts.RolePermissions;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.RolePermissions;

public sealed class RoleService(
    IRoleRepository roles,
    IAuditService audit,
    IValidator<CreateRoleRequest> validator) : IRoleService
{
    public async Task<Result<IReadOnlyList<RoleResponse>>> ListAsync(CancellationToken ct)
    {
        var all = await roles.ListAsync(ct);
        var users = await roles.CountUsersAsync(ct);
        var system = Roles.System.Select(name => all.FirstOrDefault(r => r.Name == name)).OfType<Role>();
        return Result.Ok<IReadOnlyList<RoleResponse>>(
            system.Concat(all.Where(r => !r.IsSystem)).Select(r => ToResponse(r, users)).ToList());
    }

    public async Task<Result<RoleResponse>> GetAsync(Guid roleId, CancellationToken ct) =>
        await roles.FindAsync(roleId, ct) is { } role ? ToResponse(role, await roles.CountUsersAsync(ct)) : RoleErrors.NotFound(roleId);

    public async Task<Result<RoleResponse>> CreateAsync(CreateRoleRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var role = new Role(request.Name.Trim());
        if (!await roles.TryAddAsync(role, ct)) return RoleErrors.NameTaken(role.Name!);

        await audit.RecordAsync(RoleAudit.Created(role), CancellationToken.None);
        return ToResponse(role, new Dictionary<Guid, int>());
    }

    public async Task<Result> DeleteAsync(Guid roleId, CancellationToken ct)
    {
        var role = await roles.FindAsync(roleId, ct);
        if (role is null) return RoleErrors.NotFound(roleId);
        if (role.IsSystem) return RoleErrors.IsSystem(role.Name!);
        if (!await roles.TryDeleteAsync(role, ct))
            return RoleErrors.InUse(role.Name!, (await roles.CountUsersAsync(ct)).GetValueOrDefault(roleId));

        await audit.RecordAsync(RoleAudit.Deleted(role), CancellationToken.None);
        return Result.Ok();
    }

    private static RoleResponse ToResponse(Role role, IReadOnlyDictionary<Guid, int> users) =>
        new(role.Id, role.Name!, role.IsSystem, role.HoldsEveryPermission, role.IsWorkspaceRole, users.GetValueOrDefault(role.Id));
}
