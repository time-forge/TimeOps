using TimeOps.Application.Abstractions;
using TimeOps.Provisioning.Profiles;

namespace TimeOps.Infra.Services.Profiles;

/// <summary>Templates = the built-in profiles embedded in TimeOps.Provisioning.</summary>
public sealed class BuiltInProfileTemplateSource(ProfileCatalog catalog) : IProfileTemplateSource
{
    public Task<IReadOnlyList<ProfileTemplate>> ListAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProfileTemplate>>(catalog.All.Select(p => new ProfileTemplate(p, catalog.FindYaml(p.Name)!)).ToList());

    public Task<ProfileTemplate?> FindAsync(string name, CancellationToken ct) =>
        Task.FromResult(catalog.Find(name) is { } p ? new ProfileTemplate(p, catalog.FindYaml(name)!) : null);
}
