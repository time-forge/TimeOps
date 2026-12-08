using FluentResults;

namespace TimeOps.Application.Features.Settings;

/// <summary>
/// Reads and saves database-backed settings sections (spec 2026-12-08-settings-table-design). Area services
/// (<see cref="IWorkspaceSettingsService"/>, <see cref="ISettingsService"/>) call it; endpoints never do.
/// </summary>
public interface ISettingValueService
{
    /// <summary>The saved value over the defaults (field by field); the defaults when never saved or invalid.</summary>
    Task<StoredSetting<T>> GetAsync<T>(SettingSection<T> section, Guid? workspaceId, CancellationToken ct) where T : class;

    /// <summary>
    /// Saves a validated value (creates the row on the first save) and audits <c>settings.update</c> when it changed.
    /// <paramref name="expectedChangeToken"/> set and not the row's: 409 <c>CONCURRENCY_CONFLICT</c>.
    /// </summary>
    Task<Result<StoredSetting<T>>> SaveAsync<T>(SettingSection<T> section, Guid? workspaceId, T value, Guid? expectedChangeToken,
        string actor, CancellationToken ct) where T : class;
}
