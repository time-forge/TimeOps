namespace TimeOps.Security.Rules;

/// <summary>Bounds of a rule: every request is checked against all of them, so they stay small.</summary>
public static class RuleLimits
{
    public const int NameMaxLength = 100;
    public const int MaxGroups = 5;
    public const int MaxConditionsPerGroup = 5;
    public const int MaxValuesPerCondition = 50;
    public const int ValueMaxLength = 200;

    /// <summary>Not lower: a rule on every request must still let someone in to repair it.</summary>
    public const int MinPermitLimit = 5;
    public const int MaxPermitLimit = 10_000;

    public static readonly TimeSpan MinWindow = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan MaxWindow = TimeSpan.FromHours(1);
}
