using TimeOps.Contracts.Profiles;
using TimeOps.Domains.Entities;
using TimeOps.Provisioning.Profiles;

namespace TimeOps.Application.Features.Profiles;

public static class ProfileMappings
{
    public static ProfileSummaryResponse ToSummary(this Profile p) =>
        new(p.Name, p.Description, p.Supports.Os, p.Supports.Arch, p.Steps.Count);

    public static IReadOnlyList<ProfileInputResponse> ToInputs(this Profile p) =>
        p.Inputs.Select(i => new ProfileInputResponse(i.Name, i.Type, i.Required, i.Sensitive ? null : i.Default, i.Sensitive, i.Description)).ToList();

    public static IReadOnlyList<string> ToStepNames(this Profile p) => p.Steps.Select(s => s.Name).ToList();

    public static ProfileTemplateResponse ToTemplate(this Profile p, string yaml) =>
        new(p.Name, p.Description, p.Supports.Os, p.Supports.Arch, p.ToInputs(), p.ToStepNames(), yaml);

    /// <summary><paramref name="parsed"/> null: the stored YAML no longer parses (<paramref name="parseError"/>).</summary>
    public static WorkspaceProfileResponse ToResponse(this ProvisionProfile entity, Profile? parsed, string? parseError = null) =>
        new(entity.Id, entity.Name, entity.Description, parsed?.Supports.Os ?? [], parsed?.Supports.Arch ?? [], parsed?.Steps.Count ?? 0,
            entity.SourceTemplate, entity.CreatedAt, entity.UpdatedAt, parseError);

    public static WorkspaceProfileDetailResponse ToDetail(this ProvisionProfile entity, Profile? parsed, string? parseError = null) =>
        new(entity.ToResponse(parsed, parseError), parsed?.ToInputs() ?? [], parsed?.ToStepNames() ?? [], entity.Yaml);
}
