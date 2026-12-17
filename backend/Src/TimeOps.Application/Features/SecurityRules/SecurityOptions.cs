namespace TimeOps.Application.Features.SecurityRules;

/// <summary>
/// Configuration section <c>Security</c>. Host config, not a runtime setting: it is the way back in when a rule locks
/// everyone out and the database cannot be reached by the host command.
/// </summary>
public sealed class SecurityOptions
{
    public const string SectionName = "Security";
    public const string RulesEnabledSetting = SectionName + ":" + nameof(RulesEnabled);

    /// <summary>False: the rules in the database are ignored; the system rules apply with the values of the catalog.</summary>
    public bool RulesEnabled { get; set; } = true;
}
