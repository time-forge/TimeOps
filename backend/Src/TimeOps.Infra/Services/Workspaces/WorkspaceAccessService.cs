using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Workspaces;

public sealed class WorkspaceAccessService(
    ICurrentActor actor,
    IUserRepository users,
    IWorkspaceMemberRepository members,
    IRolePermissionRepository permissions,
    IEnvironmentRepository environments) : IWorkspaceAccessService
{
    public async Task<bool> IsSystemAdminAsync(CancellationToken ct) =>
        actor.UserId is { } userId && await users.HasRoleAsync(userId, Roles.SystemAdmin, ct);

    public async Task<string?> GetRoleAsync(Guid workspaceId, CancellationToken ct) =>
        (await ListRolesAsync([workspaceId], ct)).GetValueOrDefault(workspaceId);

    public async Task<IReadOnlySet<string>> ListPermissionsAsync(Guid workspaceId, CancellationToken ct)
    {
        if (actor.UserId is not { } userId) return new HashSet<string>();
        if (await IsSystemAdminAsync(ct)) return Permissions.All.ToHashSet();
        var role = (await members.ListRolesAsync(userId, [workspaceId], ct)).GetValueOrDefault(workspaceId);
        if (role is null) return new HashSet<string>();
        if (role.HoldsEveryPermission) return Permissions.All.ToHashSet();
        // A grant of a permission that no longer exists means nothing.
        return (await permissions.ListAsync(role.Id, ct)).Where(Permissions.IsKnown).ToHashSet();
    }

    public async Task<Result> RequireAsync(Guid workspaceId, string permission, CancellationToken ct) =>
        (await ListPermissionsAsync(workspaceId, ct)).Contains(permission) ? Result.Ok() : WorkspaceErrors.PermissionRequired(permission);

    public async Task<Result> RequireEnvironmentAsync(Guid workspaceId, Guid? environmentId, CancellationToken ct) =>
        environmentId is { } id && await environments.FindAsync(workspaceId, id, ct) is { Protected: true }
            ? await RequireAsync(workspaceId, Permissions.Apps.DeployProtected, ct)
            : Result.Ok();

    public async Task<IReadOnlyDictionary<Guid, string>> ListRolesAsync(IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct)
    {
        if (actor.UserId is not { } userId) return new Dictionary<Guid, string>();
        if (await IsSystemAdminAsync(ct)) return workspaceIds.ToDictionary(id => id, _ => WorkspaceRoles.Admin);
        return (await members.ListRolesAsync(userId, workspaceIds, ct)).ToDictionary(r => r.Key, r => r.Value.Name!);
    }
}
