namespace TimeOps.EfCore.Extensions.Entities;

/// <summary>Creation and last-modification metadata. Timestamps are UTC <see cref="DateTime"/>.</summary>
public interface IAuditedEntity<out TKey> : IEntity<TKey>
{
    string CreatedBy { get; }

    DateTime CreatedAt { get; }

    string? UpdatedBy { get; }

    DateTime? UpdatedAt { get; }
}
