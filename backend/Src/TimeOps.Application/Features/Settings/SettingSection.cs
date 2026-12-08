using TimeOps.Contracts.Settings;

namespace TimeOps.Application.Features.Settings;

/// <summary>Where a settings section lives: one row installation-wide, or one per workspace.</summary>
public enum SettingScope
{
    Installation,
    Workspace,
}

/// <summary>
/// A settings section stored in the <c>settings</c> table (spec 2026-12-08-settings-table-design): its key, scope and
/// defaults. Fields missing from a saved row take the default's value, so a new field needs no migration.
/// </summary>
/// <param name="IsValid">A stored value failing it is ignored (defaults apply); null = any value.</param>
public sealed record SettingSection<T>(string Key, SettingScope Scope, T Defaults, Func<T, bool>? IsValid = null)
    where T : class;

/// <summary>The catalog of database-backed sections. Keys are stored: never change one once released.</summary>
public static class SettingSections
{
    public static readonly SettingSection<NavigationSettings> Navigation = new("navigation", SettingScope.Workspace,
        new NavigationSettings(RuntimeMode.Docker), s => Enum.IsDefined(s.RuntimeMode));
}

/// <summary>A section's value with the token of the row it came from (null when never saved: defaults).</summary>
public sealed record StoredSetting<T>(T Value, Guid? ChangeToken);
