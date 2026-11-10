using TimeOps.Provisioning.Profiles;

namespace TimeOps.Application.Abstractions;

/// <summary>A template: the parsed profile and its YAML as written.</summary>
public sealed record ProfileTemplate(Profile Profile, string Yaml);

/// <summary>Where templates come from: the built-in profiles today, a cloud catalog later (same callers).</summary>
public interface IProfileTemplateSource
{
    Task<IReadOnlyList<ProfileTemplate>> ListAsync(CancellationToken ct);

    Task<ProfileTemplate?> FindAsync(string name, CancellationToken ct);
}
