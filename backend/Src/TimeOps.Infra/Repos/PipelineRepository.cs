using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class PipelineRepository(AppDbContext db) : Repository<Pipeline>(db), IPipelineRepository
{
    public Task<Pipeline?> FindAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(p => p.WorkspaceId == workspaceId && p.Id == pipelineId, ct);

    public async Task<IReadOnlyList<Pipeline>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(p => p.WorkspaceId == workspaceId).OrderBy(p => p.Name).ToListAsync(ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptPipelineId, CancellationToken ct) =>
        Set.AnyAsync(p => p.WorkspaceId == workspaceId && p.Name == name && p.Id != exceptPipelineId, ct);

    public async Task<bool> TrySaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // ix_pipelines_workspace_id_name: the name was taken meanwhile
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<bool> TryDeleteAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct)
    {
        var runs = DbContext.Set<PipelineRun>();
        return await Set.Where(p => p.WorkspaceId == workspaceId && p.Id == pipelineId
                                    && !runs.Any(r => r.WorkspaceId == workspaceId && r.PipelineId == p.Id
                                                      && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running)))
            .ExecuteDeleteAsync(ct) == 1;
    }
}
