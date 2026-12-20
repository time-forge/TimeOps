using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Domains.Repositories;
using TimeOps.Application.Services;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;
using Microsoft.Extensions.Logging;
using TimeOps.Sources;

namespace TimeOps.Infra.Services.Workspaces;

/// <summary>
/// Workspace use cases. Business logic lives in Infra next to its adapters, but goes through Domain repositories and
/// ports only: never inject <c>AppDbContext</c> here (.claude/rules/backend.md "Services").
/// </summary>
public sealed class WorkspaceService(
    IWorkspaceRepository workspaces,
    IVariableGroupRepository variableGroups,
    IWorkspaceSlugService slugs,
    IWorkspaceAccessService access,
    ISourceCache sourceCache,
    IAuditService audit,
    ILogger<WorkspaceService> logger,
    IValidator<CreateWorkspaceRequest> createValidator,
    IValidator<UpdateWorkspaceRequest> updateValidator) : IWorkspaceService
{
    public async Task<Result<IReadOnlyList<WorkspaceResponse>>> ListAsync(CancellationToken ct)
    {
        var items = await workspaces.ListAsync(ct);
        var roles = await access.ListRolesAsync(items.Select(w => w.Id).ToList(), ct);
        return Result.Ok<IReadOnlyList<WorkspaceResponse>>(
            items.Where(w => roles.ContainsKey(w.Id)).Select(w => w.ToResponse(roles[w.Id])).ToList());
    }

    public async Task<Result<WorkspaceResponse>> GetAsync(Guid workspaceId, CancellationToken ct)
    {
        var workspace = await workspaces.FindAsync(workspaceId, ct);
        if (workspace is null) return WorkspaceErrors.NotFound(workspaceId);
        return workspace.ToResponse(await access.GetRoleAsync(workspace.Id, ct));
    }

    public async Task<Result<WorkspaceResponse>> CreateAsync(CreateWorkspaceRequest request, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        // A slug the user typed must be free; an empty one is generated and made unique by the slug service.
        string slug;
        if (string.IsNullOrWhiteSpace(request.Slug))
        {
            slug = await slugs.GenerateUniqueAsync(request.Name, ct);
        }
        else
        {
            slug = request.Slug.Trim().ToLowerInvariant();
            if (await workspaces.SlugExistsAsync(slug, exceptWorkspaceId: null, ct))
                return WorkspaceErrors.SlugTaken(slug);
        }

        var workspace = new Workspace(request.Name, slug, request.Description);
        await workspaces.AddAsync(workspace, ct);
        // Every workspace has its default variable group (id = workspace id), saved with it.
        await variableGroups.AddAsync(VariableGroup.CreateDefault(workspace.Id, workspace.CreatedBy, workspace.CreatedAt), ct);
        await workspaces.SaveChangesAsync(ct);
        await audit.RecordAsync(WorkspaceAudit.Created(workspace), CancellationToken.None);

        return workspace.ToResponse(await access.GetRoleAsync(workspace.Id, ct));
    }

    public async Task<Result<WorkspaceResponse>> UpdateAsync(Guid workspaceId, UpdateWorkspaceRequest request, CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var workspace = await workspaces.FindAsync(workspaceId, ct);
        if (workspace is null) return WorkspaceErrors.NotFound(workspaceId);

        var slug = request.Slug.Trim().ToLowerInvariant();
        // The default workspace keeps its slug: an address without a workspace opens it, and its delete guard needs it.
        if (workspace.Slug == Workspace.DefaultSlug && slug != Workspace.DefaultSlug)
            return WorkspaceErrors.DefaultWorkspaceSlug;
        if (await workspaces.SlugExistsAsync(slug, exceptWorkspaceId: workspace.Id, ct))
            return WorkspaceErrors.SlugTaken(slug);

        var (previousName, previousSlug, previousDescription) = (workspace.Name, workspace.Slug, workspace.Description);
        workspace.Update(request.Name, slug, request.Description);
        await workspaces.SaveChangesAsync(ct);
        if (WorkspaceAudit.Updated(workspace, previousName, previousSlug, previousDescription) is { } entry)
            await audit.RecordAsync(entry, CancellationToken.None);

        return workspace.ToResponse(await access.GetRoleAsync(workspace.Id, ct));
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, CancellationToken ct)
    {
        var workspace = await workspaces.FindAsync(workspaceId, ct);
        if (workspace is null) return WorkspaceErrors.NotFound(workspaceId);

        // The app always needs a workspace to work in (the default one is only created when none exists).
        if (await workspaces.CountAsync(ct) <= 1) return WorkspaceErrors.LastWorkspace;
        // An address without a workspace opens the default one.
        if (workspace.Slug == Workspace.DefaultSlug) return WorkspaceErrors.DefaultWorkspace;

        workspaces.Delete(workspace);
        await workspaces.SaveChangesAsync(ct);
        await audit.RecordAsync(WorkspaceAudit.Deleted(workspace), CancellationToken.None);

        // The workspace's fetched repositories (cache scope = workspace id). Disposable: a failure is logged only.
        try
        {
            await sourceCache.RemoveScopeAsync(workspaceId.ToString(), ct);
        }
        catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(error, "Could not remove the source cache of workspace {WorkspaceId}", workspaceId);
        }
        return Result.Ok();
    }
}
