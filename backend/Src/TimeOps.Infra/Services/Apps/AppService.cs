using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Health;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Environments;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Repositories;
using App = TimeOps.Domains.Entities.App;
using AppHealthKind = TimeOps.Domains.Entities.AppHealthKind;

namespace TimeOps.Infra.Services.Apps;

public sealed class AppService(
    IAppRepository apps,
    IClusterRepository clusters,
    IWorkspaceRepository workspaces,
    IWorkspaceSecretRepository workspaceSecrets,
    IWorkspaceVariableRepository workspaceVariables,
    IVariableGroupRepository variableGroups,
    IEnvironmentRepository environments,
    ISourceRepositoryRepository sourceRepositories,
    ISecretResolutionService resolution,
    IVariableResolutionService variableResolution,
    ISecretProtector secrets,
    IAppHealthService health,
    IWorkspaceAccessService access,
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
        var (items, total) = await apps.ListAsync(workspaceId,
            new AppFilter(request.ClusterId, search, sortBy, request.SortDesc ?? false, request.EnvironmentId), (page - 1) * pageSize, pageSize, ct);
        var names = await ClusterNamesAsync(workspaceId, ct);
        var labels = (await environments.ListAsync(workspaceId, ct)).ToDictionary(e => e.Id);
        return new PagedResponse<AppSummaryResponse>(
            items.Select(a => a.ToSummary(names.GetValueOrDefault(a.ClusterId), a.EnvironmentId is { } id ? labels.GetValueOrDefault(id) : null))
                .ToList(), total, page, pageSize);
    }

    public async Task<Result<IReadOnlyList<AppSummaryResponse>>> ListByNameAsync(Guid workspaceId, string name, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var matches = await apps.ListByNameAsync(workspaceId, name.Trim().ToLowerInvariant(), ct);
        if (matches.Count == 0) return Result.Ok<IReadOnlyList<AppSummaryResponse>>([]);
        var names = await ClusterNamesAsync(workspaceId, ct);
        var labels = (await environments.ListAsync(workspaceId, ct)).ToDictionary(e => e.Id);
        return matches.Select(a => a.ToSummary(names.GetValueOrDefault(a.ClusterId), a.EnvironmentId is { } id ? labels.GetValueOrDefault(id) : null))
            .ToList();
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

        var placed = await PlaceAsync(workspaceId, request.EnvironmentId, cluster.Id, request.Namespace, ct);
        if (placed.IsFailed) return placed.ToResult<AppResponse>();
        // No groups = the default group, whose id is the workspace id.
        var groupIds = request.VariableGroupIds ?? [workspaceId];
        var allowed = await CheckGroupsAsync(workspaceId, groupIds, cluster.Id, cluster.Name, request.Namespace, request.EnvironmentId, ct);
        if (allowed.IsFailed) return allowed.ToResult<AppResponse>();
        var git = request.Git.ToDomain(request.SourceType);
        if (git is not null && await sourceRepositories.FindAsync(workspaceId, git.RepositoryId, ct) is null)
            return AppErrors.SourceRepositoryUnknown(git.RepositoryId);
        var references = await ReferencesAsync(workspaceId, groupIds, request.SourceType.ToDomain(), request.Yaml, request.ValuesYaml,
            request.ManagedSecretKeys, ct);
        if (references.IsFailed) return references.ToResult<AppResponse>();
        var (yaml, values) = secrets.Protect(workspaceId, request.Yaml, request.ValuesYaml);
        var app = new App(workspaceId, cluster.Id, request.Name, request.Namespace, request.SourceType.ToDomain(), request.RepoUrl, request.Chart,
            request.Version, yaml, values, request.AdoptExisting, request.OverwriteSecrets,
            request.TimeoutSeconds ?? App.DefaultTimeoutSeconds, actor, Now, git);
        SetSecrets(app, references.Value.Secrets, request.ManagedSecretName, request.ManagedSecretKeys);
        app.SetVariableRefs(references.Value.Variables);
        app.SetVariableGroups(groupIds);
        app.SetEnvironment(request.EnvironmentId);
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
        // Taking it out of a protected environment would lift the protection.
        if (app.EnvironmentId != request.EnvironmentId
            && await access.RequireEnvironmentAsync(workspaceId, app.EnvironmentId, ct) is { IsFailed: true } denied) return denied;

        // Like every field of the update, the environment is replaced: null = none. Rules are checked on every save.
        var placed = await PlaceAsync(workspaceId, request.EnvironmentId, app.ClusterId, app.Namespace, ct);
        if (placed.IsFailed) return placed.ToResult<AppResponse>();
        var groupIds = request.VariableGroupIds ?? app.VariableGroupIds();
        var cluster = await clusters.FindAsync(workspaceId, app.ClusterId, ct);
        var allowed = await CheckGroupsAsync(workspaceId, groupIds, app.ClusterId, cluster?.Name ?? app.ClusterId.ToString(), app.Namespace,
            request.EnvironmentId, ct);
        if (allowed.IsFailed) return allowed.ToResult<AppResponse>();
        var git = request.Git.ToDomain(request.SourceType);
        if (git is not null && await sourceRepositories.FindAsync(workspaceId, git.RepositoryId, ct) is null)
            return AppErrors.SourceRepositoryUnknown(git.RepositoryId);
        var references = await ReferencesAsync(workspaceId, groupIds, request.SourceType.ToDomain(), request.Yaml, request.ValuesYaml,
            request.ManagedSecretKeys, ct);
        if (references.IsFailed) return references.ToResult<AppResponse>();
        var (yaml, values) = secrets.Protect(workspaceId, request.Yaml, request.ValuesYaml);
        app.Update(request.SourceType.ToDomain(), request.RepoUrl, request.Chart, request.Version, yaml, values,
            request.AdoptExisting, request.OverwriteSecrets, request.TimeoutSeconds ?? app.TimeoutSeconds, actor, Now, git);
        SetSecrets(app, references.Value.Secrets, request.ManagedSecretName, request.ManagedSecretKeys);
        app.SetVariableRefs(references.Value.Variables);
        app.SetVariableGroups(groupIds);
        app.SetEnvironment(request.EnvironmentId);
        await apps.SaveChangesAsync(ct);
        return await ResponseAsync(app, cluster?.Name, ct);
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
        // app_health has no foreign key to the application: its row goes here.
        await health.RemoveAsync(workspaceId, AppHealthKind.ClusterApplication, appId, CancellationToken.None); // the delete is done
        return Result.Ok();
    }

    private async Task<AppResponse> ResponseAsync(App app, CancellationToken ct) =>
        await ResponseAsync(app, (await clusters.FindAsync(app.WorkspaceId, app.ClusterId, ct))?.Name, ct);

    /// <summary>The response with the source decrypted from what was stored (the stored bytes are what the user gets back).</summary>
    private async Task<AppResponse> ResponseAsync(App app, string? clusterName, CancellationToken ct)
    {
        var refs = app.SecretRefs();
        var groupIds = app.VariableGroupIds();
        var current = (await resolution.ResolveAsync(app.WorkspaceId, groupIds, refs, ct)).AppliedAll();
        var last = await apps.FindLastSuccessfulApplyAsync(app.WorkspaceId, app.Id, ct);
        var changed = AppSecretReferences.Changed(refs, last, current);
        var variableRefs = app.VariableRefs();
        var variablesChanged = VariableReferences.Changed(variableRefs, last is not null, last?.VariableValuesJson,
            (await variableResolution.ResolveAsync(app.WorkspaceId, groupIds, variableRefs, ct)).AppliedAll());
        var groupNames = (await variableGroups.ListByIdsAsync(app.WorkspaceId, groupIds, ct)).ToDictionary(g => g.Id, g => g.Name);
        var source = secrets.Reveal(app.WorkspaceId, app.YamlCiphertext, app.ValuesCiphertext);
        // Only while something is deployed: after an uninstall the last apply describes objects that are gone.
        var sourceChanged = last is not null && app.InventoryCount > 0
                            && AppSourceChanges.Changed(app, last, source, secrets.Reveal(app.WorkspaceId, last.YamlCiphertext, last.ValuesCiphertext));
        var repository = app.SourceRepositoryId is { } repositoryId
            ? await sourceRepositories.FindAsync(app.WorkspaceId, repositoryId, ct)
            : null;
        var environment = app.EnvironmentId is { } environmentId ? await environments.FindAsync(app.WorkspaceId, environmentId, ct) : null;
        return app.ToResponse(clusterName, source, changed, groupNames, sourceChanged, variablesChanged, repository, environment);
    }

    /// <summary>
    /// The environment exists in the workspace (the application's FK is single-column, so this is the tenant check) and
    /// the placement rules allow it (or none) at the cluster + namespace.
    /// </summary>
    private async Task<Result> PlaceAsync(Guid workspaceId, Guid? environmentId, Guid clusterId, string @namespace, CancellationToken ct)
    {
        var all = await environments.ListAsync(workspaceId, ct);
        var environment = environmentId is { } id ? all.FirstOrDefault(e => e.Id == id) : null;
        if (environmentId is { } missing && environment is null) return EnvironmentErrors.NotFound(missing);
        var match = EnvironmentPlacement.Match(all, clusterId, @namespace);
        return match.Allows(environmentId)
            ? Result.Ok()
            : EnvironmentErrors.NotAllowed(environment?.Name, @namespace, all.Where(e => match.AllowedIds.Contains(e.Id)).Select(e => e.Name));
    }

    /// <summary>The groups exist in the workspace and their scopes allow the target (cluster + namespace).</summary>
    private async Task<Result> CheckGroupsAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, Guid clusterId, string clusterName, string @namespace,
        Guid? environmentId, CancellationToken ct)
    {
        var groups = await variableGroups.ListByIdsAsync(workspaceId, groupIds, ct);
        var unknown = groupIds.Where(id => groups.All(g => g.Id != id)).ToList();
        if (unknown.Count > 0) return AppErrors.VariableGroupUnknown(unknown);
        var denied = SecretResolution.Denied(groups, clusterId, @namespace, environmentId);
        return denied.Count > 0 ? AppErrors.VariableGroupNotAllowed(denied.Select(g => g.Name), clusterName, @namespace) : Result.Ok();
    }

    /// <summary>Names the request references; the two kinds never fall back to each other.</summary>
    private sealed record References(IReadOnlyList<string> Secrets, IReadOnlyList<string> Variables);

    /// <summary>
    /// The secret and variable names the request references, or APP_SECRET_UNKNOWN / APP_VARIABLE_UNKNOWN for names none of
    /// the attached groups holds.
    /// </summary>
    private async Task<Result<References>> ReferencesAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds,
        TimeOps.Domains.Entities.AppSourceType sourceType, string? yaml, string? values, IReadOnlyList<string>? managedKeys, CancellationToken ct)
    {
        var refs = new References(AppSecretReferences.Collect(sourceType, yaml, values, managedKeys ?? []),
            VariableReferences.Collect(sourceType, yaml, values));
        var secretsMissing = (await resolution.ResolveAsync(workspaceId, groupIds, refs.Secrets, ct)).Missing;
        if (secretsMissing.Count > 0)
        {
            var available = (await workspaceSecrets.ListByGroupsAsync(workspaceId, groupIds, ct)).Select(s => s.Name).Distinct().ToList();
            return AppErrors.SecretUnknown(secretsMissing.Select(m => (m, AppSecretReferences.Suggest(m, available))));
        }
        var variablesMissing = (await variableResolution.ResolveAsync(workspaceId, groupIds, refs.Variables, ct)).Missing;
        if (variablesMissing.Count > 0)
        {
            var available = (await workspaceVariables.ListByGroupsAsync(workspaceId, groupIds, ct)).Select(v => v.Name).Distinct().ToList();
            return AppErrors.VariableUnknown(variablesMissing.Select(m => (m, AppSecretReferences.Suggest(m, available))));
        }
        return refs;
    }

    private static void SetSecrets(App app, IReadOnlyList<string> refs, string? managedName, IReadOnlyList<string>? managedKeys)
    {
        var keys = managedKeys ?? [];
        app.SetSecrets(refs, keys.Count == 0 ? null : string.IsNullOrWhiteSpace(managedName) ? app.Name + ManagedSecretSuffix : managedName.Trim(), keys);
    }

    private async Task<IReadOnlyDictionary<Guid, string>> ClusterNamesAsync(Guid workspaceId, CancellationToken ct) =>
        (await clusters.ListAsync(workspaceId, ct)).ToDictionary(c => c.Id, c => c.Name);
}
