namespace TimeOps.Contracts.SecurityRules;

/// <summary><c>rate_limit</c> counts matching requests per client; <c>custom</c> decides at once, without a number.</summary>
public enum SecurityRuleKind
{
    RateLimit,
    Custom,
}

/// <summary><c>block</c> refuses with 429 (a custom rule with 403); <c>log</c> refuses nobody and only logs.</summary>
public enum SecurityRuleAction
{
    Block,
    Log,
}

/// <summary><c>client_ip</c> is for custom rules only: a rate limit counts every client on its own.</summary>
public enum SecurityRuleField
{
    Path,
    Method,
    ClientIp,
}

/// <summary>
/// <c>starts_with</c>, <c>not_starts_with</c> and <c>wildcard</c> are for paths only. In a wildcard <c>*</c> is one whole segment, at
/// the end everything below.
/// </summary>
public enum SecurityRuleOperator
{
    In,
    NotIn,
    StartsWith,
    NotStartsWith,
    Wildcard,
}

public sealed record SecurityRuleCondition(SecurityRuleField Field, SecurityRuleOperator Operator, IReadOnlyList<string> Values);

/// <summary>At most <paramref name="PermitLimit"/> requests per client in each window.</summary>
public sealed record SecurityRuleRateLimit(int PermitLimit, int WindowSeconds);

/// <summary>What create and update share.</summary>
public interface ISecurityRuleRequest
{
    string Name { get; }
    SecurityRuleAction Action { get; }
    IReadOnlyList<IReadOnlyList<SecurityRuleCondition>> Conditions { get; }
    SecurityRuleRateLimit? RateLimit { get; }
}

/// <param name="Conditions">Groups: the rule matches when all conditions of any group match.</param>
/// <param name="RateLimit">Required for kind <c>rate_limit</c>, null for <c>custom</c>.</param>
public sealed record CreateSecurityRuleRequest(
    string Name,
    SecurityRuleKind Kind,
    SecurityRuleAction Action,
    bool Enabled,
    IReadOnlyList<IReadOnlyList<SecurityRuleCondition>> Conditions,
    SecurityRuleRateLimit? RateLimit) : ISecurityRuleRequest;

/// <param name="Conditions">A system rule: send back the ones it has.</param>
/// <param name="ChangeToken">The token read with the rule; null skips the check for a newer change.</param>
public sealed record UpdateSecurityRuleRequest(
    string Name,
    SecurityRuleAction Action,
    bool Enabled,
    IReadOnlyList<IReadOnlyList<SecurityRuleCondition>> Conditions,
    SecurityRuleRateLimit? RateLimit,
    Guid? ChangeToken = null) : ISecurityRuleRequest;

/// <param name="IsSystem">Brought by TimeOps: not deletable, conditions fixed.</param>
public sealed record SecurityRuleResponse(
    Guid Id,
    string Name,
    bool IsSystem,
    SecurityRuleKind Kind,
    SecurityRuleAction Action,
    bool Enabled,
    IReadOnlyList<IReadOnlyList<SecurityRuleCondition>> Conditions,
    SecurityRuleRateLimit? RateLimit,
    Guid ChangeToken,
    string CreatedBy,
    DateTime CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt);

/// <param name="RulesEnabled">False when the host's configuration ignores every rule but the system rules.</param>
/// <param name="ClientIp">The caller's address as the rules see it; null when unknown.</param>
/// <param name="Items">In order, system rules first.</param>
public sealed record SecurityRuleListResponse(bool RulesEnabled, string? ClientIp, IReadOnlyList<SecurityRuleResponse> Items);
