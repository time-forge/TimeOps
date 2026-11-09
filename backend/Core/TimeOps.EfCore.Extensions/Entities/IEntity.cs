namespace TimeOps.EfCore.Extensions.Entities;

public interface IEntity<out TKey>
{
    TKey Id { get; }
}
