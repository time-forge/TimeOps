using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Repositories;
using App = TimeOps.Domains.Entities.App;

namespace TimeOps.Infra.Services.Apps;

public sealed class AppService(
    IAppRepository apps,
    IClusterRepository clusters,
    IWorkspaceRepository workspaces,
    IWorkspaceSecretRepository workspaceSecrets,
    ISecretProtector secrets,
    TimeProvider time,
    IValidator<CreateAppRequest> createValidator,
    IValidator<UpdateAppRequest> updateValidator,
    IValidator<AppListRequest> listValidator) : IAppService
{
    private const string ManagedSecretSuffix = "-secrets";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<PagedResponse<AppSummaryResponse>>> ListAsync(Guid workspaceId, AppListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim().ToLowerInvariant();
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy;
        var (items, total) = await apps.ListAsync(workspaceId, new AppFilter(request.ClusterId, search, sortBy, request.SortDesc ?? false),
            (page - 1) * pageSize, pageSize, ct);
        var names = await ClusterNamesAsync(workspaceId, ct);
        return new PagedResponse<AppSummaryResponse>(items.Select(a => a.ToSummary(names.GetValueOrDefault(a.ClusterId))).ToList(), total, page, pageSize);
    }

    public async Task<Result<AppResponse>> GetAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return AppErrors.NotFound(appId);
        return await ResponseAsync(app, ct);
    }

    public async Task<Result<AppResponse>> CreateAsync(Guid workspaceId, CreateAppRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var cluster = await clusters.FindAsync(workspaceId, request.ClusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(request.ClusterId);
        if (await apps.NameExistsAsync(workspaceId, cluster.Id, request.Namespace, request.Name, null, ct))
            return AppErrors.NameTaken(request.Name, request.Namespace);

        var references = await ReferencesAsync(workspaceId, request.SourceType.ToDomain(), request.Yaml, request.ValuesYaml,
            request.ManagedSecretKeys, ct);
        if (references.IsFailed) return references.ToResult<AppResponse>();
        var (yaml, values) = secrets.Protect(workspaceId, request.Yaml, request.ValuesYaml);
        var app = new App(workspaceId, cluster.Id, request.Name, request.Namespace, request.SourceType.ToDomain(), request.RepoUrl, request.Chart,
            request.Version, yaml, values, request.AdoptExisting, request.OverwriteSecrets,
            request.TimeoutSeconds ?? App.DefaultTimeoutSeconds, actor, Now);
        SetSecrets(app, references.Value, request.ManagedSecretName, request.ManagedSecretKeys);
        await apps.AddAsync(app, ct);
        await apps.SaveChangesAsync(ct);
        return await ResponseAsync(app, cluster.Name, ct);
    }

    public async Task<Result<AppResponse>> UpdateAsync(Guid workspaceId, Guid appId, UpdateAppRequest request, string actor, CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return AppErrors.NotFound(appId);

        var references = await ReferencesAsync(workspaceId, request.SourceType.ToDomain(), request.Yaml, request.ValuesYaml,
            request.ManagedSecretKeys, ct);
        if (references.IsFailed) return references.ToResult<AppResponse>();
        var (yaml, values) = secrets.Protect(workspaceId, request.Yaml, request.ValuesYaml);
        app.Update(request.SourceType.ToDomain(), request.RepoUrl, request.Chart, request.Version, yaml, values,
            request.AdoptExisting, request.OverwriteSecrets, request.TimeoutSeconds ?? app.TimeoutSeconds, actor, Now);
        SetSecrets(app, references.Value, request.ManagedSecretName, request.ManagedSecretKeys);
        await apps.SaveChangesAsync(ct);
        return await ResponseAsync(app, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid appId, bool forget, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return AppErrors.NotFound(appId);
        // A run in progress would finish against a deleted application and leave its objects unmanaged.
        if (await apps.HasActiveRunAsync(workspaceId, appId, ct)) return AppErrors.RunActive(app.Name);
        if (app.InventoryCount > 0 && !forget) return AppErrors.NotUninstalled(app.Name);
        apps.Delete(app);
        await apps.SaveChangesAsync(ct);
        return Result.Ok();
    }

    private async Task<AppResponse> ResponseAsync(App app, CancellationToken ct) =>
        await ResponseAsync(app, (await clusters.FindAsync(app.WorkspaceId, app.ClusterId, ct))?.Name, ct);

    /// <summary>The response with the source decrypted from what was stored (the stored bytes are what the user gets back).</summary>
    private async Task<AppResponse> ResponseAsync(App app, string? clusterName, CancellationToken ct)
    {
        var refs = app.SecretRefs();
        var current = (await workspaceSecrets.ListByNamesAsync(app.WorkspaceId, refs, ct)).ToDictionary(s => s.Name, s => s.Version, StringComparer.Ordinal);
        var changed = AppSecretReferences.Changed(refs, await apps.FindLastSuccessfulApplyAsync(app.WorkspaceId, app.Id, ct), current);
        return app.ToResponse(clusterName, secrets.Reveal(app.WorkspaceId, app.YamlCiphertext, app.ValuesCiphertext), changed);
    }

    /// <summary>The secret names the request references, or APP_SECRET_UNKNOWN for names the workspace does not have.</summary>
    private async Task<Result<IReadOnlyList<string>>> ReferencesAsync(Guid workspaceId, TimeOps.Domains.Entities.AppSourceType sourceType, string? yaml,
        string? values, IReadOnlyList<string>? managedKeys, CancellationToken ct)
    {
        var refs = AppSecretReferences.Collect(sourceType, yaml, values, managedKeys ?? []);
        if (refs.Count == 0) return Result.Ok(refs);
        var existing = (await workspaceSecrets.ListByNamesAsync(workspaceId, refs, ct)).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var missing = refs.Where(r => !existing.Contains(r)).ToList();
        if (missing.Count == 0) return Result.Ok(refs);
        var all = (await workspaceSecrets.ListAsync(workspaceId, ct)).Select(s => s.Name).ToList();
        return AppErrors.SecretUnknown(missing.Select(m => (m, AppSecretReferences.Suggest(m, all))));
    }

    private static void SetSecrets(App app, IReadOnlyList<string> refs, string? managedName, IReadOnlyList<string>? managedKeys)
    {
        var keys = managedKeys ?? [];
        app.SetSecrets(refs, keys.Count == 0 ? null : string.IsNullOrWhiteSpace(managedName) ? app.Name + ManagedSecretSuffix : managedName.Trim(), keys);
    }

    private async Task<IReadOnlyDictionary<Guid, string>> ClusterNamesAsync(Guid workspaceId, CancellationToken ct) =>
        (await clusters.ListAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name);
}
