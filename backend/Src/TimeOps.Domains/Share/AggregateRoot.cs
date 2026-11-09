using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Share;

public abstract class AggregateRoot : AuditedEntity<Guid>
{
    /// <summary>Actor used when no user identity exists (desktop/local mode, startup seeding, background work).</summary>
    public const string SystemActor = "System";

    protected AggregateRoot(string? createdBy, DateTime? createdAt = null)
        : base(Guid.CreateVersion7())
    {
        SetCreatedBy(createdBy ?? SystemActor, createdAt);
    }

    protected AggregateRoot()
    {
    }
}
