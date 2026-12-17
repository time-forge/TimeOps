namespace TimeOps.Application.Services;

/// <summary>Runs on startup, after migrations.</summary>
public interface ISecurityRuleBootstrapService
{
    /// <summary>Adds every missing rule of <c>SystemSecurityRules</c>; never changes one that is there. Idempotent.</summary>
    Task EnsureSystemRulesAsync(CancellationToken ct);
}
