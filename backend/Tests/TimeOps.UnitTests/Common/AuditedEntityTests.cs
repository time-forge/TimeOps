using TimeOps.EfCore.Extensions.Entities;
using Xunit;

namespace TimeOps.UnitTests.Common;

/// <summary>The audit columns every entity inherits: the creator is written once, every timestamp is UTC.</summary>
public sealed class AuditedEntityTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private sealed class Sample : AuditedEntity<Guid>
    {
        public void Create(string actor, DateTime? at = null) => SetCreatedBy(actor, at);

        public void Update(string actor, DateTime? at = null) => SetUpdatedBy(actor, at);
    }

    [Fact]
    public void SetCreatedBy_Again_KeepsTheFirstActorAndTime()
    {
        var entity = new Sample();
        entity.Create("first", Now);

        entity.Create("second", Now.AddDays(1));

        Assert.Equal(("first", Now), (entity.CreatedBy, entity.CreatedAt));
    }

    [Fact]
    public void LocalTimes_AreStoredAsUtc()
    {
        var entity = new Sample();

        entity.Create("tester", Now.ToLocalTime());
        entity.Update("tester", Now.ToLocalTime());

        Assert.Equal((Now, DateTimeKind.Utc), (entity.CreatedAt, entity.CreatedAt.Kind));
        Assert.Equal((Now, DateTimeKind.Utc), (entity.UpdatedAt!.Value, entity.UpdatedAt.Value.Kind));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void BlankActor_Throws(string actor)
    {
        Assert.Throws<ArgumentException>(() => new Sample().Create(actor));
        Assert.Throws<ArgumentException>(() => new Sample().Update(actor));
    }
}
