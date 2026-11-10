using FluentResults;
using TimeOps.Contracts.Profiles;

namespace TimeOps.Application.Features.Profiles;

/// <summary>Read-only template catalog (global, not workspace-scoped).</summary>
public interface IProfileTemplateService
{
    /// <summary>Summaries ordered by name; <paramref name="search"/> matches name or description, case-insensitive.</summary>
    Task<Result<IReadOnlyList<ProfileSummaryResponse>>> ListAsync(string? search, CancellationToken ct);

    Task<Result<ProfileTemplateResponse>> GetAsync(string name, CancellationToken ct);
}
