using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.EfCore.Extensions.Repos;

public class Repository<TEntity>(DbContext dbContext) : IRepository<TEntity>
    where TEntity : class
{
    protected DbContext DbContext { get; } = dbContext;

    protected DbSet<TEntity> Set => DbContext.Set<TEntity>();

    public virtual async ValueTask AddAsync(TEntity entity, CancellationToken cancellationToken = default) =>
        await Set.AddAsync(entity, cancellationToken).ConfigureAwait(false);

    public virtual void Delete(TEntity entity) => Set.Remove(entity);

    public Task<bool> ExistsAsync(Expression<Func<TEntity, bool>> filter, CancellationToken cancellationToken = default) =>
        Set.AnyAsync(filter, cancellationToken);

    public Task<int> CountAsync(Expression<Func<TEntity, bool>> filter, CancellationToken cancellationToken = default) =>
        Set.CountAsync(filter, cancellationToken);

    public IQueryable<TEntity> Query() => Set;

    public IQueryable<TEntity> QueryNoTracking() => Set.AsNoTracking();

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        DbContext.SaveChangesAsync(cancellationToken);
}
