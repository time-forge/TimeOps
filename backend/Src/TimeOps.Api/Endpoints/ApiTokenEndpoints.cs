using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.ApiTokens;
using TimeOps.Contracts.ApiTokens;

namespace TimeOps.Api.Endpoints;

/// <summary>
/// Personal access tokens for MCP clients (docs/api/auth.md). Session cookie only: a token never creates or lists
/// tokens (tokens authenticate on <c>/mcp</c> alone). Users manage their own; system admins see and revoke every one.
/// </summary>
public sealed class ApiTokenEndpoints : IEndpoint
{
    public const string MineGroup = "/auth/tokens";
    public const string AdminGroup = "/admin/tokens";
    public const string Tag = "Access tokens";
    public const string Root = "";
    public const string ById = "/{tokenId:guid}";

    public static class Operations
    {
        public const string ListMine = "ListMyApiTokens";
        public const string Create = "CreateApiToken";
        public const string RevokeMine = "RevokeMyApiToken";
        public const string ListAll = "ListAllApiTokens";
        public const string Revoke = "RevokeApiToken";
    }

    public void Map(RouteGroupBuilder group)
    {
        var mine = group.MapGroup(MineGroup).WithTags(Tag);

        mine.MapGet(Root, async (ClaimsPrincipal user, HttpContext http, IApiTokenService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListMineAsync(UserId(user), ct)))
            .WithName(Operations.ListMine)
            .Produces<ApiResponse<IReadOnlyList<ApiTokenResponse>>>();

        mine.MapPost(Root, async (CreateApiTokenRequest request, ClaimsPrincipal user, HttpContext http, IApiTokenService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(UserId(user), request, ct)))
            .WithName(Operations.Create)
            .Produces<ApiResponse<CreatedApiTokenResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        mine.MapDelete(ById, async (Guid tokenId, ClaimsPrincipal user, HttpContext http, IApiTokenService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.RevokeMineAsync(UserId(user), tokenId, ct)))
            .WithName(Operations.RevokeMine)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        var admin = group.MapGroup(AdminGroup).WithTags(Tag).RequireAuthorization(Policies.SystemAdmin);

        admin.MapGet(Root, async (HttpContext http, IApiTokenService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAllAsync(ct)))
            .WithName(Operations.ListAll)
            .Produces<ApiResponse<IReadOnlyList<ApiTokenResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        admin.MapDelete(ById, async (Guid tokenId, HttpContext http, IApiTokenService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.RevokeAsync(tokenId, ct)))
            .WithName(Operations.Revoke)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }

    /// <summary>Identity puts the user id in <see cref="ClaimTypes.NameIdentifier"/> (authenticated callers only).</summary>
    private static Guid UserId(ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)
                   ?? throw new InvalidOperationException("Authenticated principal without a user id."));
}
