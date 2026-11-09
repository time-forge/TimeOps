namespace TimeOps.EfCore.Extensions.Entities;

public abstract class Entity<TKey> : IEntity<TKey>
{
    protected Entity()
    {
    }

    protected Entity(TKey id)
    {
        Id = id;
    }

    public TKey Id { get; private set; } = default!;
}
