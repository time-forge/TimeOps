using TimeOps.Application.Features.Variables;

namespace TimeOps.Application.Services;

/// <summary>Loads what <see cref="VariableResolution"/> needs from the repository (one query per call).</summary>
public interface IVariableResolutionService
{
    /// <summary>The variables <paramref name="names"/> resolve to from <paramref name="groupIds"/> (in order).</summary>
    Task<ResolvedVariables> ResolveAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, IReadOnlyCollection<string> names, CancellationToken ct);
}
