using FluentResults;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.SourceRepositories;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Sources;
using DomainAuthType = TimeOps.Domains.Entities.SourceAuthType;

namespace TimeOps.Infra.Services.SourceRepositories;

public sealed class SourceRepositoryService(
    ISourceRepositoryRepository repositories,
    IAppRepository apps,
    IWorkspaceRepository workspaces,
    ISecretProtector secrets,
    ISourceFetcher fetcher,
    ISourceCache cache,
    IOptions<SourcesOptions> sourcesOptions,
    IAuditService audit,
    TimeProvider time,
    ILogger<SourceRepositoryService> logger,
    IValidator<CreateSourceRepositoryRequest> createValidator,
    IValidator<UpdateSourceRepositoryRequest> updateValidator,
    IValidator<TestSourceRepositoryRequest> testValidator,
    IValidator<TestSourceConnectionRequest> testConnectionValidator) : ISourceRepositoryService
{
    private const string TargetType = "SourceRepository";
    private const string HeadRevision = "HEAD";
    private const string UrlDetail = "url";
    private const string AuthTypeDetail = "authType";
    private const string TokenChangedDetail = "tokenChanged";

    private SourcesOptions Options => sourcesOptions.Value;
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<SourceRepositoryResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        return (await repositories.ListAsync(workspaceId, ct)).Select(r => r.ToResponse()).ToList();
    }

    public async Task<Result<SourceRepositoryResponse>> GetAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct) =>
        await repositories.FindAsync(workspaceId, repositoryId, ct) is { } repository
            ? repository.ToResponse()
            : SourceRepositoryErrors.NotFound(repositoryId);

    public async Task<Result<SourceRepositoryResponse>> CreateAsync(Guid workspaceId, CreateSourceRepositoryRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var location = Parse(request.Url, workspaceId);
        if (location.IsFailed) return location.ToResult();
        if (request.AuthType == Contracts.SourceRepositories.SourceAuthType.Token && string.IsNullOrEmpty(request.Token))
            return SourceRepositoryErrors.TokenRequired;
        if (await repositories.NameExistsAsync(workspaceId, request.Name, ct)) return SourceRepositoryErrors.NameTaken(request.Name);
        if (await repositories.NormalizedUrlExistsAsync(workspaceId, location.Value.NormalizedUrl, null, ct))
            return SourceRepositoryErrors.UrlTaken(location.Value.NormalizedUrl);

        var authType = request.AuthType.ToDomain();
        var repository = new SourceRepository(workspaceId, request.Name, request.Url.Trim(), location.Value.NormalizedUrl, request.Description,
            authType, request.Username, EncryptToken(workspaceId, authType, request.Token), actor, Now);
        await repositories.AddAsync(repository, ct);
        await repositories.SaveChangesAsync(ct);
        await RecordAsync(repository, AuditActions.SourceRepositoryCreate, Details(repository, tokenChanged: repository.HasToken), ct);
        return repository.ToResponse();
    }

    public async Task<Result<SourceRepositoryResponse>> UpdateAsync(Guid workspaceId, Guid repositoryId, UpdateSourceRepositoryRequest request,
        string actor, CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var repository = await repositories.FindAsync(workspaceId, repositoryId, ct);
        if (repository is null) return SourceRepositoryErrors.NotFound(repositoryId);
        var location = Parse(request.Url, workspaceId);
        if (location.IsFailed) return location.ToResult();
        var authType = request.AuthType.ToDomain();
        // Null keeps the stored token: an omitted field must never drop a credential silently.
        var newToken = string.IsNullOrEmpty(request.Token) ? null : request.Token;
        if (authType == DomainAuthType.Token && newToken is null && !repository.HasToken) return SourceRepositoryErrors.TokenRequired;
        if (await repositories.NormalizedUrlExistsAsync(workspaceId, location.Value.NormalizedUrl, repositoryId, ct))
            return SourceRepositoryErrors.UrlTaken(location.Value.NormalizedUrl);

        // The old location, parsed before the update: its cache entry goes when the URL changes.
        var previous = Parse(repository.Url, workspaceId).ValueOrDefault;
        var hadToken = repository.HasToken;
        repository.Update(request.Url.Trim(), location.Value.NormalizedUrl, request.Description, authType, request.Username,
            EncryptToken(workspaceId, authType, newToken), actor, Now);
        await repositories.SaveChangesAsync(ct);
        if (previous is not null && previous.CacheKey != location.Value.CacheKey) await RemoveCacheAsync(previous, ct);
        await RecordAsync(repository, AuditActions.SourceRepositoryUpdate,
            Details(repository, tokenChanged: newToken is not null || hadToken != repository.HasToken), ct);
        return repository.ToResponse();
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct)
    {
        var repository = await repositories.FindAsync(workspaceId, repositoryId, ct);
        if (repository is null) return SourceRepositoryErrors.NotFound(repositoryId);
        if (await apps.ListNamesUsingSourceRepositoryAsync(workspaceId, repositoryId, ct) is { Count: > 0 } users)
            return SourceRepositoryErrors.InUse(repository.Name, users);
        repositories.Delete(repository);
        await repositories.SaveChangesAsync(ct);
        await RemoveCacheAsync(Parse(repository.Url, workspaceId).ValueOrDefault, ct);
        await RecordAsync(repository, AuditActions.SourceRepositoryDelete, Details(repository, tokenChanged: false), ct);
        return Result.Ok();
    }

    public async Task<Result<SourceTestResponse>> TestAsync(Guid workspaceId, Guid repositoryId, TestSourceRepositoryRequest request,
        CancellationToken ct)
    {
        var validation = await testValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var repository = await repositories.FindAsync(workspaceId, repositoryId, ct);
        if (repository is null) return SourceRepositoryErrors.NotFound(repositoryId);
        var location = Parse(repository.Url, workspaceId);
        if (location.IsFailed) return location.ToResult();

        var result = await ResolveAsync(location.Value, StoredCredentials(repository), request.Revision, ct);
        repository.RecordTest(result.Ok, result.Error?.Message, result.Sha, result.TestedAt);
        await repositories.SaveChangesAsync(ct);
        return result;
    }

    public async Task<Result<SourceTestResponse>> TestConnectionAsync(Guid workspaceId, TestSourceConnectionRequest request, CancellationToken ct)
    {
        var validation = await testConnectionValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var location = Parse(request.Url, workspaceId);
        if (location.IsFailed) return location.ToResult();

        SourceCredentials credentials = SourceCredentials.None;
        if (request.AuthType == Contracts.SourceRepositories.SourceAuthType.Token)
        {
            if (!string.IsNullOrEmpty(request.Token)) credentials = new SourceCredentials.HttpsToken(request.Username?.Trim() ?? "", request.Token);
            // The stored token is reused only against the repository's own URL: never sent to a host the caller picks.
            else if (request.RepositoryId is { } id && await repositories.FindAsync(workspaceId, id, ct) is { HasToken: true } saved
                     && saved.NormalizedUrl == location.Value.NormalizedUrl)
                credentials = new SourceCredentials.HttpsToken(request.Username?.Trim() ?? "", DecryptToken(saved));
            else return SourceRepositoryErrors.TokenRequired;
        }
        return await ResolveAsync(location.Value, credentials, request.Revision, ct);
    }

    private async Task<SourceTestResponse> ResolveAsync(SourceLocation location, SourceCredentials credentials, string? revision, CancellationToken ct)
    {
        try
        {
            var resolved = await fetcher.ResolveAsync(location, credentials, string.IsNullOrWhiteSpace(revision) ? HeadRevision : revision.Trim(), ct);
            return new SourceTestResponse(true, resolved.Sha, resolved.Ref, null, Now);
        }
        catch (SourceException error)
        {
            return new SourceTestResponse(false, null, null, new SourceTestError(error.Kind.ToContract(), error.Message), Now);
        }
    }

    private Result<SourceLocation> Parse(string url, Guid workspaceId)
    {
        try
        {
            return SourceLocation.Parse(url.Trim(), workspaceId.ToString(), Options);
        }
        catch (SourceException error)
        {
            return SourceRepositoryErrors.UrlInvalid(error.Message);
        }
    }

    private string? EncryptToken(Guid workspaceId, DomainAuthType authType, string? token) =>
        authType == DomainAuthType.Token && !string.IsNullOrEmpty(token)
            ? secrets.Encrypt(token, new SecretScope(workspaceId, SecretPurposes.SourceToken))
            : null;

    private string DecryptToken(SourceRepository repository) =>
        secrets.Decrypt(repository.TokenCiphertext!, new SecretScope(repository.WorkspaceId, SecretPurposes.SourceToken));

    private SourceCredentials StoredCredentials(SourceRepository repository) =>
        repository.AuthType == DomainAuthType.Token && repository.HasToken
            ? new SourceCredentials.HttpsToken(repository.Username ?? "", DecryptToken(repository))
            : SourceCredentials.None;

    /// <summary>The cache is disposable: a failure to clean it is logged, never returned.</summary>
    private async Task RemoveCacheAsync(SourceLocation? location, CancellationToken ct)
    {
        if (location is null) return;
        try
        {
            await cache.RemoveAsync(location, ct);
        }
        catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(error, "Could not remove the source cache entry of {Url}", location.NormalizedUrl);
        }
    }

    private static Dictionary<string, object?> Details(SourceRepository repository, bool tokenChanged) => new()
    {
        [UrlDetail] = repository.NormalizedUrl,
        [AuthTypeDetail] = repository.AuthType.ToContract().ToString(),
        [TokenChangedDetail] = tokenChanged,
    };

    private Task RecordAsync(SourceRepository repository, string action, IReadOnlyDictionary<string, object?> details, CancellationToken ct) =>
        audit.RecordAsync(new AuditEntry(repository.WorkspaceId, AuditCategory.SourceRepository, action, AuditOutcome.Succeeded, TargetType,
            repository.Id.ToString(), repository.Name, null, details), ct);
}
