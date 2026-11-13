using FluentResults;
using TimeOps.Contracts.SourceRepositories;

namespace TimeOps.Application.Features.SourceRepositories;

/// <summary>Git repositories of a workspace: CRUD and "test connection". Changes are audited; tokens never leave encrypted.</summary>
public interface ISourceRepositoryService
{
    Task<Result<IReadOnlyList<SourceRepositoryResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<SourceRepositoryResponse>> GetAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct);

    Task<Result<SourceRepositoryResponse>> CreateAsync(Guid workspaceId, CreateSourceRepositoryRequest request, string actor, CancellationToken ct);

    Task<Result<SourceRepositoryResponse>> UpdateAsync(Guid workspaceId, Guid repositoryId, UpdateSourceRepositoryRequest request, string actor,
        CancellationToken ct);

    /// <summary>Deletes the row, then the repository's cache entry.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct);

    /// <summary>Resolves the revision with the stored credentials and records the result. A failed test is a result, not an error.</summary>
    Task<Result<SourceTestResponse>> TestAsync(Guid workspaceId, Guid repositoryId, TestSourceRepositoryRequest request, CancellationToken ct);

    /// <summary>Same for an unsaved form; nothing is stored.</summary>
    Task<Result<SourceTestResponse>> TestConnectionAsync(Guid workspaceId, TestSourceConnectionRequest request, CancellationToken ct);
}
