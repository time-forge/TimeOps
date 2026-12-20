using TimeOps.Application.Features.Secrets;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Variables;

/// <summary>The variables an application gets for its referenced names, and the names no attached group holds.</summary>
public sealed record ResolvedVariables(IReadOnlyDictionary<string, WorkspaceVariable> Found, IReadOnlyList<string> Missing)
{
    /// <summary>name → group and value, for recording on a run or comparing with one.</summary>
    public IReadOnlyDictionary<string, AppliedVariable> AppliedAll() =>
        Found.ToDictionary(p => p.Key, p => new AppliedVariable(p.Value.GroupId, p.Value.Value), StringComparer.Ordinal);

    /// <summary>name → value, for substitution.</summary>
    public IReadOnlyDictionary<string, string> Values() => Found.ToDictionary(p => p.Key, p => p.Value.Value, StringComparer.Ordinal);
}

/// <summary>How <c>${{ vars.NAME }}</c> picks a value: only among variables, never a secret (<see cref="GroupResolution"/>).</summary>
public static class VariableResolution
{
    public static ResolvedVariables Resolve(IReadOnlyList<Guid> groupOrder, IReadOnlyCollection<string> names, IEnumerable<WorkspaceVariable> candidates)
    {
        var (found, missing) = GroupResolution.Resolve(groupOrder, names, candidates);
        return new ResolvedVariables(found, missing);
    }
}
