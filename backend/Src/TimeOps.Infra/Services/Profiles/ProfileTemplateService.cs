using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Profiles;
using TimeOps.Contracts.Profiles;

namespace TimeOps.Infra.Services.Profiles;

public sealed class ProfileTemplateService(IProfileTemplateSource templates) : IProfileTemplateService
{
    public async Task<Result<IReadOnlyList<ProfileSummaryResponse>>> ListAsync(string? search, CancellationToken ct)
    {
        var term = search?.Trim();
        var all = await templates.ListAsync(ct);
        return Result.Ok<IReadOnlyList<ProfileSummaryResponse>>(all
            .Where(t => string.IsNullOrEmpty(term)
                        || t.Profile.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || t.Profile.Description.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Profile.Name, StringComparer.Ordinal)
            .Select(t => t.Profile.ToSummary())
            .ToList());
    }

    public async Task<Result<ProfileTemplateResponse>> GetAsync(string name, CancellationToken ct) =>
        await templates.FindAsync(name, ct) is { } template
            ? template.Profile.ToTemplate(template.Yaml)
            : ProfileErrors.TemplateNotFound(name);
}
