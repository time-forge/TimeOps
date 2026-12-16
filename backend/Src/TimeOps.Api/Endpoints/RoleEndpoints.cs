using TimeOps.Api.Configs;
using TimeOps.Application.Features.RolePermissions;
using TimeOps.Contracts.RolePermissions;

namespace TimeOps.Api.Endpoints;

/// <summary>What the role <c>user</c> may do: system admins only.</summary>
public sealed class RoleEndpoints : IEndpoint
{
    public const string Group = "/admin/roles";
    public const string Tag = "Roles";
    public const string UserPermissions = "/user/permissions";

    public static class Operations
    {
        public const string Get = "GetRolePermissions";
        public const string Update = "UpdateRolePermissions";
    }

    public void Map(RouteGroupBuilder group)
    {
        var roles = group.MapGroup(Group).WithTags(Tag).RequireAuthorization(Policies.SystemAdmin);

        roles.MapGet(UserPermissions, async (HttpContext http, IRolePermissionService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<RolePermissionsResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        roles.MapPut(UserPermissions, async (UpdateRolePermissionsRequest request, HttpContext http, IRolePermissionService service,
                CancellationToken ct) => ApiResults.FromResult(http, await service.UpdateAsync(request, ct)))
            .WithName(Operations.Update)
            .Produces<ApiResponse<RolePermissionsResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
