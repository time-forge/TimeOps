using TimeOps.Api.Configs;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Terminal;
using TimeOps.Application.Features.Users;
using TimeOps.Contracts.Users;

namespace TimeOps.Api.Endpoints;

/// <summary>Users of the installation: system admins only.</summary>
public sealed class UserEndpoints : IEndpoint
{
    public const string Group = "/admin/users";
    public const string Tag = "Users";
    public const string Root = "";
    public const string ById = "/{userId:guid}";
    public const string RolesOf = ById + "/roles";
    public const string Lock = ById + "/lock";
    public const string Unlock = ById + "/unlock";
    public const string TwoFactor = ById + "/two-factor";

    public static class Operations
    {
        public const string List = "GetUsers";
        public const string Create = "CreateUser";
        public const string UpdateRoles = "UpdateUserRoles";
        public const string Lock = "LockUser";
        public const string Unlock = "UnlockUser";
        public const string ResetTwoFactor = "ResetUserTwoFactor";
        public const string Delete = "DeleteUser";
    }

    public void Map(RouteGroupBuilder group)
    {
        var users = group.MapGroup(Group).WithTags(Tag).RequireAuthorization(Policies.SystemAdmin);

        users.MapGet(Root, async (HttpContext http, IUserService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<UserResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        users.MapPost(Root, async (CreateUserRequest request, HttpContext http, IUserService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(request, ct)))
            .WithName(Operations.Create)
            .Produces<ApiResponse<UserResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        users.MapPut(RolesOf, async (Guid userId, UpdateUserRolesRequest request, HttpContext http, IUserService service,
                ITerminalService terminals, CancellationToken ct) =>
            {
                var result = await service.UpdateRolesAsync(userId, request, ct);
                // Permissions are checked when a terminal opens: an open one must not outlive them.
                if (result.IsSuccess) await terminals.CloseAllForUserAsync(userId);
                return ApiResults.FromResult(http, result);
            })
            .WithName(Operations.UpdateRoles)
            .Produces<ApiResponse<UserResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        users.MapPost(Lock, async (Guid userId, HttpContext http, IUserService service, ITerminalService terminals, CancellationToken ct) =>
            {
                var result = await service.LockAsync(userId, ct);
                if (result.IsSuccess) await terminals.CloseAllForUserAsync(userId);
                return ApiResults.FromResult(http, result);
            })
            .WithName(Operations.Lock)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        users.MapPost(Unlock, async (Guid userId, HttpContext http, IUserService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UnlockAsync(userId, ct)))
            .WithName(Operations.Unlock)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        users.MapDelete(TwoFactor, async (Guid userId, HttpContext http, ITwoFactorService service, ITerminalService terminals,
                CancellationToken ct) =>
            {
                var result = await service.ResetAsync(userId, ct);
                if (result.IsSuccess) await terminals.CloseAllForUserAsync(userId);
                return ApiResults.FromResult(http, result);
            })
            .WithName(Operations.ResetTwoFactor)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        users.MapDelete(ById, async (Guid userId, HttpContext http, IUserService service, ITerminalService terminals, CancellationToken ct) =>
            {
                var result = await service.DeleteAsync(userId, ct);
                if (result.IsSuccess) await terminals.CloseAllForUserAsync(userId);
                return ApiResults.FromResult(http, result);
            })
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
