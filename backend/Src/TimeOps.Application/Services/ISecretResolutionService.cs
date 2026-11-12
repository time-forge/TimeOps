using TimeOps.Application.Features.Secrets;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Services;

/// <summary>Loads what <see cref="SecretResolution"/> needs from the repositories (one query per call).</summary>
public interface ISecretResolutionService
{
    /// <summary>The secrets <paramref name="names"/> resolve to from <paramref name="groupIds"/> (in order).</summary>
    Task<ResolvedSecrets> ResolveAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, IReadOnlyCollection<string> names, CancellationToken ct);

    /// <summary>
    /// True when <paramref name="app"/>, with <paramref name="groupIds"/> attached (its current groups, or a run
    /// snapshot's), resolves <paramref name="name"/> to the secret of <paramref name="groupId"/>: it references the name
    /// and no later group holds it.
    /// </summary>
    Task<bool> ResolvesFromAsync(App app, IReadOnlyList<Guid> groupIds, string name, Guid groupId, CancellationToken ct);
}
