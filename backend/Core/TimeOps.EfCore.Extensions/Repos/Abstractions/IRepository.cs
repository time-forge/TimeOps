using System.Linq.Expressions;

namespace TimeOps.EfCore.Extensions.Repos.Abstractions;

/// <summary>Generic repository. Aggregate repositories extend it with named, workspace-scoped queries.</summary>
public interface IRepository<TEntity> where TEntity : class
{
    ValueTask AddAsync(TEntity entity, CancellationToken cancellationToken = default);

    void Delete(TEntity entity);

    Task<bool> ExistsAsync(Expression<Func<TEntity, bool>> filter, CancellationToken cancellationToken = default);

    Task<int> CountAsync(Expression<Func<TEntity, bool>> filter, CancellationToken cancellationToken = default);

    IQueryable<TEntity> Query();

    IQueryable<TEntity> QueryNoTracking();

    /// <summary>The unit of work: saves every change tracked in this scope.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
