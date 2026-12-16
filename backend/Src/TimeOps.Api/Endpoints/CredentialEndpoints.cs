using TimeOps.Api.Configs;
using TimeOps.Application.Features.Credentials;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Credentials;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>The workspace credential library: named credentials (and the TimeOps key) that servers and repositories pick.</summary>
public sealed class CredentialEndpoints : IEndpoint
{
    public const string Group = "/credentials";
    public const string Tag = "Credentials";
    public const string Root = "/";
    public const string ById = "/{credentialId:guid}";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "GetCredentials";
        public const string Get = "GetCredential";
        public const string Create = "CreateCredential";
        public const string Update = "UpdateCredential";
        public const string Delete = "DeleteCredential";
    }

    public void Map(RouteGroupBuilder group)
    {
        var credentials = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        credentials.MapGet(Root, async (Guid workspaceId, HttpContext http, ICredentialService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<CredentialResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        credentials.MapGet(ById, async (Guid workspaceId, Guid credentialId, HttpContext http, ICredentialService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, credentialId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<CredentialResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        credentials.MapPost(Root, async (Guid workspaceId, CreateCredentialRequest request, HttpContext http, ICredentialService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Credentials.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<CredentialResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        credentials.MapPut(ById, async (Guid workspaceId, Guid credentialId, UpdateCredentialRequest request, HttpContext http,
                    ICredentialService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, credentialId, request, ct)))
            .RequirePermission(Permissions.Credentials.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<CredentialResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        credentials.MapDelete(ById, async (Guid workspaceId, Guid credentialId, HttpContext http, ICredentialService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, credentialId, ct)))
            .RequirePermission(Permissions.Credentials.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
