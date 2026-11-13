using FluentResults;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Credentials;
using TimeOps.Application.Features.SourceRepositories;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Sources;

namespace TimeOps.Infra.Services.SourceRepositories;

public sealed class SourceRepositoryService(
    ISourceRepositoryRepository repositories,
    ICredentialRepository credentials,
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
    private const string CredentialDetail = "credentialId";
    private const string CredentialUnreadable =
        "The credential cannot be decrypted (the encryption keys changed): enter its secret again in Credentials.";

    private SourcesOptions Options => sourcesOptions.Value;
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<SourceRepositoryResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var names = (await credentials.ListLibraryAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name);
        return (await repositories.ListAsync(workspaceId, ct))
            .Select(r => r.ToResponse(r.CredentialId is { } id ? names.GetValueOrDefault(id) : null)).ToList();
    }

    public async Task<Result<SourceRepositoryResponse>> GetAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct) =>
        await repositories.FindAsync(workspaceId, repositoryId, ct) is { } repository
            ? await ResponseAsync(repository, ct)
            : SourceRepositoryErrors.NotFound(repositoryId);

    public async Task<Result<SourceRepositoryResponse>> CreateAsync(Guid workspaceId, CreateSourceRepositoryRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var location = Parse(request.Url, workspaceId);
        if (location.IsFailed) return location.ToResult();
        var credential = await GitCredentialAsync(workspaceId, request.CredentialId, ct);
        if (credential.IsFailed) return credential.ToResult();
        if (await repositories.NameExistsAsync(workspaceId, request.Name, ct)) return SourceRepositoryErrors.NameTaken(request.Name);
        if (await repositories.NormalizedUrlExistsAsync(workspaceId, location.Value.NormalizedUrl, null, ct))
            return SourceRepositoryErrors.UrlTaken(location.Value.NormalizedUrl);

        var repository = new SourceRepository(workspaceId, request.Name, request.Url.Trim(), location.Value.NormalizedUrl, request.Description,
            request.CredentialId, actor, Now);
        await repositories.AddAsync(repository, ct);
        await repositories.SaveChangesAsync(ct);
        await RecordAsync(repository, AuditActions.SourceRepositoryCreate, ct);
        return repository.ToResponse(credential.Value?.Name);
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
        var credential = await GitCredentialAsync(workspaceId, request.CredentialId, ct);
        if (credential.IsFailed) return credential.ToResult();
        if (await repositories.NormalizedUrlExistsAsync(workspaceId, location.Value.NormalizedUrl, repositoryId, ct))
            return SourceRepositoryErrors.UrlTaken(location.Value.NormalizedUrl);

        // The old location, parsed before the update: its cache entry goes when the URL changes.
        var previous = Parse(repository.Url, workspaceId).ValueOrDefault;
        repository.Update(request.Url.Trim(), location.Value.NormalizedUrl, request.Description, request.CredentialId, actor, Now);
        await repositories.SaveChangesAsync(ct);
        if (previous is not null && previous.CacheKey != location.Value.CacheKey) await RemoveCacheAsync(previous, ct);
        await RecordAsync(repository, AuditActions.SourceRepositoryUpdate, ct);
        return repository.ToResponse(credential.Value?.Name);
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
        await RecordAsync(repository, AuditActions.SourceRepositoryDelete, ct);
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
        var credential = await GitCredentialAsync(workspaceId, repository.CredentialId, ct);
        if (credential.IsFailed) return credential.ToResult();

        if (credential.Value is { } used)
            await audit.RecordAsync(CredentialAudit.Used(used, CredentialAudit.Purposes.RepositoryTest, location.Value.NormalizedUrl,
                new Dictionary<string, object?> { [CredentialAudit.Details.RepositoryId] = repository.Id }), ct);
        var result = await ResolveAsync(location.Value, credential.Value, request.Revision, ct);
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
        var credential = await GitCredentialAsync(workspaceId, request.CredentialId, ct);
        if (credential.IsFailed) return credential.ToResult();
        // An unsaved form may name any URL: the trace says where this credential's secret went.
        if (credential.Value is { } used)
            await audit.RecordAsync(CredentialAudit.Used(used, CredentialAudit.Purposes.RepositoryTest, location.Value.NormalizedUrl), ct);
        return await ResolveAsync(location.Value, credential.Value, request.Revision, ct);
    }

    /// <summary>The library credential a repository logs in with (token or username_password); no id = public.</summary>
    private async Task<Result<Credential?>> GitCredentialAsync(Guid workspaceId, Guid? credentialId, CancellationToken ct)
    {
        if (credentialId is not { } id) return Result.Ok<Credential?>(null);
        var credential = await credentials.FindAsync(workspaceId, id, ct);
        if (credential is null || (credential.IsPrivate && !credential.IsWorkspaceKey)) return CredentialErrors.NotFound(id);
        return CredentialConsumers.Allows(CredentialConsumers.GitKinds, credential)
            ? Result.Ok<Credential?>(credential)
            : CredentialConsumers.NotSupported(credential, CredentialConsumers.GitRepository, CredentialConsumers.GitKinds);
    }

    private async Task<SourceTestResponse> ResolveAsync(SourceLocation location, Credential? credential, string? revision, CancellationToken ct)
    {
        try
        {
            var login = credential is null ? SourceCredentials.None : GitCredentials.From(credential, secrets);
            var resolved = await fetcher.ResolveAsync(location, login, string.IsNullOrWhiteSpace(revision) ? HeadRevision : revision.Trim(), ct);
            return new SourceTestResponse(true, resolved.Sha, resolved.Ref, null, Now);
        }
        catch (SourceException error)
        {
            return new SourceTestResponse(false, null, null, new SourceTestError(error.Kind.ToContract(), error.Message), Now);
        }
        catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or FormatException)
        {
            return new SourceTestResponse(false, null, null, new SourceTestError(SourceErrorKind.Failed.ToContract(), CredentialUnreadable), Now);
        }
    }

    private async Task<SourceRepositoryResponse> ResponseAsync(SourceRepository repository, CancellationToken ct) =>
        repository.ToResponse(repository.CredentialId is { } id ? (await credentials.FindAsync(repository.WorkspaceId, id, ct))?.Name : null);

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

    private Task RecordAsync(SourceRepository repository, string action, CancellationToken ct) =>
        audit.RecordAsync(new AuditEntry(repository.WorkspaceId, AuditCategory.SourceRepository, action, AuditOutcome.Succeeded, TargetType,
            repository.Id.ToString(), repository.Name, null,
            new Dictionary<string, object?> { [UrlDetail] = repository.NormalizedUrl, [CredentialDetail] = repository.CredentialId }), ct);
}
