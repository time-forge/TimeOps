namespace TimeOps.Security.Rules;

/// <summary>Where the application keeps its rules (a table, a file, ...).</summary>
public interface IRuleSource
{
    /// <summary>The rules that apply now, in order. Switched-off rules are left out.</summary>
    Task<IReadOnlyList<RuleDefinition>> LoadAsync(CancellationToken ct);
}
