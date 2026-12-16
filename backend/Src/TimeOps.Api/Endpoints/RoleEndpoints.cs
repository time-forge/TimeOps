using TimeOps.Api.Configs;
using TimeOps.Application.Features.RolePermissions;
using TimeOps.Contracts.RolePermissions;

namespace TimeOps.Api.Endpoints;

/// <summary>The roles of the installation and what each may do: system admins only.</summary>
public sealed class RoleEndpoints : IEndpoint
{
    public const string Group = "/admin/roles";
    public const string Tag = "Roles";
    public const string ById = "/{roleId:guid}";
    public const string PermissionsOf = ById + "/permissions";

    public static class Operations
    {
        public const string List = "ListRoles";
        public const string Get = "GetRole";
        public const string Create = "CreateRole";
        public const string Update = "UpdateRole";
        public const string Delete = "DeleteRole";
        public const string GetPermissions = "GetRolePermissions";
        public const string UpdatePermissions = "UpdateRolePermissions";
    }

    public void Map(RouteGroupBuilder group)
    {
        var roles = group.MapGroup(Group).WithTags(Tag).RequireAuthorization(Policies.SystemAdmin);

        roles.MapGet("", async (HttpContext http, IRoleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<RoleResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        roles.MapGet(ById, async (Guid roleId, HttpContext http, IRoleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(roleId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<RoleResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        roles.MapPost("", async (CreateRoleRequest request, HttpContext http, IRoleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(request, ct)))
            .WithName(Operations.Create)
            .Produces<ApiResponse<RoleResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        roles.MapPut(ById, async (Guid roleId, UpdateRoleRequest request, HttpContext http, IRoleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(roleId, request, ct)))
            .WithName(Operations.Update)
            .Produces<ApiResponse<RoleResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        roles.MapDelete(ById, async (Guid roleId, HttpContext http, IRoleService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(roleId, ct)))
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        roles.MapGet(PermissionsOf, async (Guid roleId, HttpContext http, IRolePermissionService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(roleId, ct)))
            .WithName(Operations.GetPermissions)
            .Produces<ApiResponse<RolePermissionsResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        roles.MapPut(PermissionsOf, async (Guid roleId, UpdateRolePermissionsRequest request, HttpContext http,
                IRolePermissionService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(roleId, request, ct)))
            .WithName(Operations.UpdatePermissions)
            .Produces<ApiResponse<RolePermissionsResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
