using System.ComponentModel.DataAnnotations;

namespace TimeOps.EfCore.Extensions.Entities;

/// <summary>
/// Base class for entities with audit columns. All timestamps are UTC. The audit columns are mapped here once
/// (max length by attribute, required/optional from nullability), so entity configurations never repeat them.
/// </summary>
public abstract class AuditedEntity<TKey> : Entity<TKey>, IAuditedEntity<TKey>
{
    public const int ActorMaxLength = 500;

    protected AuditedEntity()
    {
    }

    protected AuditedEntity(TKey id)
        : base(id)
    {
    }

    [MaxLength(ActorMaxLength)]
    public string CreatedBy { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }

    [MaxLength(ActorMaxLength)]
    public string? UpdatedBy { get; private set; }

    public DateTime? UpdatedAt { get; private set; }

    protected void SetCreatedBy(string actor, DateTime? createdAt = null)
    {
        if (!string.IsNullOrEmpty(CreatedBy)) return;
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        CreatedBy = actor;
        CreatedAt = ToUtc(createdAt ?? DateTime.UtcNow);
    }

    protected void SetUpdatedBy(string actor, DateTime? updatedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        UpdatedBy = actor;
        UpdatedAt = ToUtc(updatedAt ?? DateTime.UtcNow);
    }

    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
}
