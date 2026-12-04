using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Services;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

public sealed class DockerAppService(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IWorkspaceRepository workspaces,
    DockerHostSessions sessions,
    ISecretProtector secrets,
    ISecretGroupRepository secretGroups,
    IWorkspaceSecretRepository workspaceSecrets,
    ISecretResolutionService resolution,
    IValidator<CreateDockerAppRequest> createValidator,
    IValidator<UpdateDockerAppRequest> updateValidator,
    IValidator<DockerAppListRequest> listValidator,
    TimeProvider time) : IDockerAppService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<PagedResponse<DockerAppSummaryResponse>>> ListAsync(Guid workspaceId, DockerAppListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim().ToLowerInvariant();
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy;
        var (items, total) = await apps.ListAsync(workspaceId, new DockerAppFilter(request.DockerHostId, search, sortBy, request.SortDesc ?? false),
            (page - 1) * pageSize, pageSize, ct);
        var names = (await hosts.ListAsync(workspaceId, ct)).ToDictionary(h => h.Id, h => h.Name);
        return new PagedResponse<DockerAppSummaryResponse>(items.Select(a => a.ToSummary(names.GetValueOrDefault(a.DockerHostId))).ToList(),
            total, page, pageSize);
    }

    public async Task<Result<DockerAppResponse>> GetAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        return await ResponseAsync(app, ct);
    }

    public async Task<Result<DockerAppResponse>> CreateAsync(Guid workspaceId, CreateDockerAppRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, request.DockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(request.DockerHostId);
        if (await apps.NameExistsAsync(workspaceId, host.Id, request.Name, ct)) return DockerAppErrors.NameTaken(request.Name, host.Name);

        // No groups = the default group, whose id is the workspace id.
        var groupIds = request.SecretGroupIds ?? [workspaceId];
        var refs = await SecretRefsAsync(workspaceId, groupIds, request.Compose, ct);
        if (refs.IsFailed) return refs.ToResult<DockerAppResponse>();

        var app = new DockerApp(workspaceId, host.Id, request.Name, secrets.ProtectCompose(workspaceId, request.Compose),
            request.TimeoutSeconds ?? DockerApp.DefaultTimeoutSeconds, actor, Now);
        app.SetSecretGroups(groupIds);
        app.SetSecretRefs(refs.Value);
        await apps.AddAsync(app, ct);
        await apps.SaveChangesAsync(ct);
        return app.ToResponse(host.Name, request.Compose);
    }

    public async Task<Result<DockerAppResponse>> UpdateAsync(Guid workspaceId, Guid appId, UpdateDockerAppRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var groupIds = request.SecretGroupIds ?? app.SecretGroupIds();
        var refs = await SecretRefsAsync(workspaceId, groupIds, request.Compose, ct);
        if (refs.IsFailed) return refs.ToResult<DockerAppResponse>();
        app.Update(secrets.ProtectCompose(workspaceId, request.Compose), request.TimeoutSeconds ?? app.TimeoutSeconds, actor, Now);
        app.SetSecretGroups(groupIds);
        app.SetSecretRefs(refs.Value);
        await apps.SaveChangesAsync(ct);
        return await ResponseAsync(app, ct);
    }

    public async Task<Result<DockerAppResponse>> RefreshAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var host = await hosts.FindAsync(workspaceId, app.DockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(app.DockerHostId);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var containers = await session.Client.PsAsync(new ComposeProject(app.Name), ct);
            app.RecordContainers(DockerMappings.WriteContainers(containers), Now);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        await apps.SaveChangesAsync(ct);
        return app.ToResponse(host.Name, secrets.RevealCompose(workspaceId, app.ComposeCiphertext));
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid appId, bool forget, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        // A run in progress would finish against a deleted application and leave its containers unmanaged.
        if (await apps.HasActiveRunAsync(workspaceId, appId, ct)) return DockerAppErrors.RunActive(app.Name);
        if (app.Deployed && !forget) return DockerAppErrors.Deployed(app.Name);
        apps.Delete(app);
        await apps.SaveChangesAsync(ct);
        return Result.Ok();
    }

    /// <summary>
    /// The groups exist and have no scopes (phase 2a), and every name the compose file references is held by one of them;
    /// the referenced names, or DOCKER_APP_SECRET_UNKNOWN with the closest name of those groups.
    /// </summary>
    private async Task<Result<IReadOnlyList<string>>> SecretRefsAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, string compose,
        CancellationToken ct)
    {
        var groups = await secretGroups.ListByIdsAsync(workspaceId, groupIds, ct);
        var unknown = groupIds.Where(id => groups.All(g => g.Id != id)).ToList();
        if (unknown.Count > 0) return DockerAppErrors.SecretGroupUnknown(unknown);
        var scoped = groups.Where(g => g.Scopes.Count > 0).Select(g => g.Name).ToList();
        if (scoped.Count > 0) return DockerAppErrors.SecretGroupScoped(scoped);

        var refs = DockerSecrets.Collect(compose);
        if (refs.Count == 0) return Result.Ok(refs);
        var resolved = await resolution.ResolveAsync(workspaceId, groupIds, refs, ct);
        if (resolved.Missing.Count == 0) return Result.Ok(refs);
        var available = (await workspaceSecrets.ListByGroupsAsync(workspaceId, groupIds, ct)).Select(s => s.Name).Distinct().ToList();
        return DockerAppErrors.SecretUnknown(resolved.Missing.Select(m => (m, AppSecretReferences.Suggest(m, available))));
    }

    private async Task<DockerAppResponse> ResponseAsync(DockerApp app, CancellationToken ct) =>
        app.ToResponse((await hosts.FindAsync(app.WorkspaceId, app.DockerHostId, ct))?.Name, secrets.RevealCompose(app.WorkspaceId, app.ComposeCiphertext));
}
