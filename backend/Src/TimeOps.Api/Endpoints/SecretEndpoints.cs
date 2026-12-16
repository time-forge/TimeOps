using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Secrets;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Secrets;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Workspace secrets applications reference as <c>${{ secrets.NAME }}</c>. Values are write-only.</summary>
public sealed class SecretEndpoints : IEndpoint
{
    public const string Group = "/secrets";
    public const string Tag = "Secrets";
    public const string Root = "/";
    public const string ById = "/{secretId:guid}";
    public const string ApplySuffix = "/apply";
    public const string Apply = ById + ApplySuffix;
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetSecrets";
        public const string Create = "CreateSecret";
        public const string Update = "UpdateSecret";
        public const string Delete = "DeleteSecret";
        public const string Apply = "ApplySecret";
    }

    public void Map(RouteGroupBuilder group)
    {
        var secrets = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        secrets.MapGet(Root, async (Guid workspaceId, HttpContext http, ISecretService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<WorkspaceSecretResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        secrets.MapPost(Root, async (Guid workspaceId, CreateSecretRequest request, ClaimsPrincipal user, HttpContext http, ISecretService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Secrets.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<WorkspaceSecretResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        secrets.MapPut(ById, async (Guid workspaceId, Guid secretId, UpdateSecretRequest request, ClaimsPrincipal user, HttpContext http,
                    ISecretService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, secretId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Secrets.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<WorkspaceSecretResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        secrets.MapDelete(ById, async (Guid workspaceId, Guid secretId, HttpContext http, ISecretService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, secretId, ct)))
            .RequirePermission(Permissions.Secrets.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        secrets.MapPost(Apply, async (Guid workspaceId, Guid secretId, ApplySecretRequest request, ClaimsPrincipal user, HttpContext http,
                    ISecretService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ApplyAsync(workspaceId, secretId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Secrets.Edit)
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Apply)
            .Produces<ApiResponse<IReadOnlyList<SecretApplyResultResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
