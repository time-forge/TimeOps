using System.Text.Json;
using System.Text.Json.Serialization;
using TimeOps.Contracts.SecurityRules;
using TimeOps.Domains.Entities;
using TimeOps.Security.Rules;
using ActionContract = TimeOps.Contracts.SecurityRules.SecurityRuleAction;
using ActionEntity = TimeOps.Domains.Entities.SecurityRuleAction;
using KindContract = TimeOps.Contracts.SecurityRules.SecurityRuleKind;
using KindEntity = TimeOps.Domains.Entities.SecurityRuleKind;

namespace TimeOps.Application.Features.SecurityRules;

/// <summary>
/// Request → library rule (to validate and compare) → stored row → library rule (to apply) and response. A value a request
/// should not have becomes an undefined one, which <see cref="RuleValidator"/> refuses with its field.
/// </summary>
public static class SecurityRuleMappings
{
    private const int Undefined = -1;

    /// <summary>The stored form of conditions: camelCase, enums as snake-case strings (the same as the Api's JSON).</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    public static RuleDefinition ToDefinition(this ISecurityRuleRequest request, RuleKind kind) =>
        new(Guid.Empty, request.Name?.Trim()!, kind, ToRule(request.Action), ToRule(request.Conditions),
            request.RateLimit is { } limit ? new RateLimit(limit.PermitLimit, TimeSpan.FromSeconds(limit.WindowSeconds)) : null);

    /// <summary>An update does not name the kind: only a rate limit has a number of requests.</summary>
    public static RuleKind UpdatedKind(this UpdateSecurityRuleRequest request) =>
        request.RateLimit is null ? RuleKind.Custom : RuleKind.RateLimit;

    /// <summary>The rule to apply. Conditions that cannot be read become none, which makes the rule invalid, never wider.</summary>
    public static RuleDefinition ToDefinition(this SecurityRule rule) =>
        new(rule.Id, rule.Name, rule.Kind.ToRule(), ToRule(rule.Action), rule.ReadConditions(),
            rule is { PermitLimit: { } permits, WindowSeconds: { } seconds } ? new RateLimit(permits, TimeSpan.FromSeconds(seconds)) : null);

    public static SecurityRuleResponse ToResponse(this SecurityRule rule) =>
        new(rule.Id, rule.Name, rule.IsSystem, ToContract(rule.Kind), ToContract(rule.Action), rule.Enabled,
            [.. rule.ReadConditions().Select(group => group.Select(ToContract).ToList())],
            rule is { PermitLimit: { } permits, WindowSeconds: { } seconds } ? new SecurityRuleRateLimit(permits, seconds) : null,
            rule.ChangeToken, rule.CreatedBy, rule.CreatedAt, rule.UpdatedBy, rule.UpdatedAt);

    public static string Serialize(IReadOnlyList<IReadOnlyList<RuleCondition>> conditions) => JsonSerializer.Serialize(conditions, Json);

    public static RuleKind ToRule(this KindContract kind) => kind switch
    {
        KindContract.RateLimit => RuleKind.RateLimit,
        KindContract.Custom => RuleKind.Custom,
        _ => (RuleKind)Undefined,
    };

    public static RuleKind ToRule(this KindEntity kind) => kind switch
    {
        KindEntity.RateLimit => RuleKind.RateLimit,
        KindEntity.Custom => RuleKind.Custom,
        _ => throw new InvalidOperationException($"No rule kind for {kind}."),
    };

    public static KindEntity ToEntity(this RuleKind kind) => kind switch
    {
        RuleKind.RateLimit => KindEntity.RateLimit,
        RuleKind.Custom => KindEntity.Custom,
        _ => throw new InvalidOperationException($"No stored kind for {kind}."),
    };

    public static ActionEntity ToEntity(this RuleAction action) => action switch
    {
        RuleAction.Block => ActionEntity.Block,
        RuleAction.Log => ActionEntity.Log,
        _ => throw new InvalidOperationException($"No stored action for {action}."),
    };

    /// <summary>A system rule's conditions are the catalog's, whatever the row says.</summary>
    private static IReadOnlyList<IReadOnlyList<RuleCondition>> ReadConditions(this SecurityRule rule)
    {
        if (rule.SystemKey is { } key) return SystemSecurityRules.Find(key)?.Definition.Conditions ?? [];
        try
        {
            return rule.Conditions is { } json && JsonSerializer.Deserialize<List<List<RuleCondition>>>(json, Json) is { } groups
                && groups.TrueForAll(group => group is not null && group.TrueForAll(c => c is { Values: not null }))
                ? groups
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static RuleAction ToRule(ActionContract action) => action switch
    {
        ActionContract.Block => RuleAction.Block,
        ActionContract.Log => RuleAction.Log,
        _ => (RuleAction)Undefined,
    };

    private static RuleAction ToRule(ActionEntity action) => action switch
    {
        ActionEntity.Block => RuleAction.Block,
        ActionEntity.Log => RuleAction.Log,
        _ => throw new InvalidOperationException($"No rule action for {action}."),
    };

    /// <summary>Nulls of the JSON stay nulls: the validator reports them.</summary>
    private static IReadOnlyList<IReadOnlyList<RuleCondition>> ToRule(IReadOnlyList<IReadOnlyList<SecurityRuleCondition>>? groups) =>
        groups?.Select(group => group?.Select(c => c is null ? null! : new RuleCondition(ToRule(c.Field), ToRule(c.Operator), c.Values))
            .ToList()!).ToList()!;

    private static RuleField ToRule(SecurityRuleField field) => field switch
    {
        SecurityRuleField.Path => RuleField.Path,
        SecurityRuleField.Method => RuleField.Method,
        SecurityRuleField.ClientIp => RuleField.ClientIp,
        _ => (RuleField)Undefined,
    };

    private static RuleOperator ToRule(SecurityRuleOperator op) => op switch
    {
        SecurityRuleOperator.In => RuleOperator.In,
        SecurityRuleOperator.NotIn => RuleOperator.NotIn,
        SecurityRuleOperator.StartsWith => RuleOperator.StartsWith,
        SecurityRuleOperator.NotStartsWith => RuleOperator.NotStartsWith,
        SecurityRuleOperator.Wildcard => RuleOperator.Wildcard,
        _ => (RuleOperator)Undefined,
    };

    private static KindContract ToContract(KindEntity kind) => kind switch
    {
        KindEntity.RateLimit => KindContract.RateLimit,
        KindEntity.Custom => KindContract.Custom,
        _ => throw new InvalidOperationException($"No response kind for {kind}."),
    };

    private static ActionContract ToContract(ActionEntity action) => action switch
    {
        ActionEntity.Block => ActionContract.Block,
        ActionEntity.Log => ActionContract.Log,
        _ => throw new InvalidOperationException($"No response action for {action}."),
    };

    private static SecurityRuleCondition ToContract(RuleCondition condition) => new(
        condition.Field switch
        {
            RuleField.Path => SecurityRuleField.Path,
            RuleField.Method => SecurityRuleField.Method,
            RuleField.ClientIp => SecurityRuleField.ClientIp,
            _ => throw new InvalidOperationException($"No response field for {condition.Field}."),
        },
        condition.Operator switch
        {
            RuleOperator.In => SecurityRuleOperator.In,
            RuleOperator.NotIn => SecurityRuleOperator.NotIn,
            RuleOperator.StartsWith => SecurityRuleOperator.StartsWith,
            RuleOperator.NotStartsWith => SecurityRuleOperator.NotStartsWith,
            RuleOperator.Wildcard => SecurityRuleOperator.Wildcard,
            _ => throw new InvalidOperationException($"No response operator for {condition.Operator}."),
        },
        condition.Values);
}
