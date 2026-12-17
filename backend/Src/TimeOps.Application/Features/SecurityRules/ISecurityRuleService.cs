using FluentResults;
using TimeOps.Contracts.SecurityRules;

namespace TimeOps.Application.Features.SecurityRules;

/// <summary>
/// The rules for requests to TimeOps itself. The host lets only system admins call it. A change applies at once in this
/// process and within 30 seconds in others. Every change is audited.
/// </summary>
public interface ISecurityRuleService
{
    Task<Result<SecurityRuleListResponse>> ListAsync(CancellationToken ct);

    /// <summary>409 <c>SECURITY_RULE_BLOCKS_YOU</c> for a switched-on rule that would lock the caller out; the same on update.</summary>
    Task<Result<SecurityRuleResponse>> CreateAsync(CreateSecurityRuleRequest request, CancellationToken ct);

    /// <summary>409 <c>CONCURRENCY_CONFLICT</c> when the rule changed since it was read; 409 <c>SECURITY_RULE_IS_SYSTEM</c> for
    /// other conditions on a system rule.</summary>
    Task<Result<SecurityRuleResponse>> UpdateAsync(Guid ruleId, UpdateSecurityRuleRequest request, CancellationToken ct);

    /// <summary>409 <c>SECURITY_RULE_IS_SYSTEM</c> for a system rule.</summary>
    Task<Result> DeleteAsync(Guid ruleId, CancellationToken ct);

    /// <summary>
    /// Switches every rule off except the system rules: the way back in from the host (<c>disable-security-rules</c>).
    /// Returns the names of the rules it switched off.
    /// </summary>
    Task<Result<IReadOnlyList<string>>> DisableAllAsync(CancellationToken ct);
}
