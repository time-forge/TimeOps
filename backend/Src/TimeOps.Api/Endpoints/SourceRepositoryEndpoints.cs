using System.Security.Claims;
using TimeOps.Application.Features.SourceRepositories;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.SourceRepositories;

namespace TimeOps.Api.Endpoints;

/// <summary>Git repositories connected to a workspace (Argo CD "repositories"): CRUD and test connection.</summary>
public sealed class SourceRepositoryEndpoints : IEndpoint
{
    public const string Group = "/source-repositories";
    public const string Tag = "Source repositories";
    public const string Root = "/";
    public const string ById = "/{repositoryId:guid}";
    public const string TestById = ById + "/test";
    public const string Test = "/test";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetSourceRepositories";
        public const string Get = "GetSourceRepository";
        public const string Create = "CreateSourceRepository";
        public const string Update = "UpdateSourceRepository";
        public const string Delete = "DeleteSourceRepository";
        public const string TestSaved = "TestSourceRepository";
        public const string TestConnection = "TestSourceConnection";
    }

    public void Map(RouteGroupBuilder group)
    {
        var repositories = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        repositories.MapGet(Root, async (Guid workspaceId, HttpContext http, ISourceRepositoryService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<SourceRepositoryResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        repositories.MapGet(ById, async (Guid workspaceId, Guid repositoryId, HttpContext http, ISourceRepositoryService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, repositoryId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<SourceRepositoryResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        repositories.MapPost(Root, async (Guid workspaceId, CreateSourceRepositoryRequest request, ClaimsPrincipal user, HttpContext http,
                    ISourceRepositoryService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .WithName(Operations.Create)
            .Produces<ApiResponse<SourceRepositoryResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        repositories.MapPut(ById, async (Guid workspaceId, Guid repositoryId, UpdateSourceRepositoryRequest request, ClaimsPrincipal user,
                    HttpContext http, ISourceRepositoryService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, repositoryId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .WithName(Operations.Update)
            .Produces<ApiResponse<SourceRepositoryResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        repositories.MapDelete(ById, async (Guid workspaceId, Guid repositoryId, HttpContext http, ISourceRepositoryService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, repositoryId, ct)))
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        repositories.MapPost(TestById, async (Guid workspaceId, Guid repositoryId, TestSourceRepositoryRequest request, HttpContext http,
                    ISourceRepositoryService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.TestAsync(workspaceId, repositoryId, request, ct)))
            .WithName(Operations.TestSaved)
            .Produces<ApiResponse<SourceTestResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        repositories.MapPost(Test, async (Guid workspaceId, TestSourceConnectionRequest request, HttpContext http,
                    ISourceRepositoryService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.TestConnectionAsync(workspaceId, request, ct)))
            .WithName(Operations.TestConnection)
            .Produces<ApiResponse<SourceTestResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
