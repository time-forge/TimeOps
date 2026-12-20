namespace TimeOps.Domains.Entities;

/// <summary>A named value of a <see cref="VariableGroup"/>: a secret or a variable. The last attached group holding a name wins.</summary>
public interface IGroupedValue
{
    Guid GroupId { get; }

    string Name { get; }
}
