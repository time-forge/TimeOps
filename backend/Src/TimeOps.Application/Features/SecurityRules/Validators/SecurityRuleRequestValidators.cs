using FluentValidation;
using TimeOps.Contracts.SecurityRules;
using TimeOps.Domains.Entities;
using TimeOps.Security.Rules;

namespace TimeOps.Application.Features.SecurityRules.Validators;

public sealed class CreateSecurityRuleRequestValidator : AbstractValidator<CreateSecurityRuleRequest>
{
    public CreateSecurityRuleRequestValidator() =>
        RuleFor(x => x).Custom((request, context) => SecurityRuleChecks.Run(context, request.ToDefinition(request.Kind.ToRule())));
}

/// <summary>The kind of a rule never changes, so the request does not say it: the number of requests tells. The service compares.</summary>
public sealed class UpdateSecurityRuleRequestValidator : AbstractValidator<UpdateSecurityRuleRequest>
{
    public UpdateSecurityRuleRequestValidator() =>
        RuleFor(x => x).Custom((request, context) => SecurityRuleChecks.Run(context, request.ToDefinition(request.UpdatedKind())));
}

/// <summary>The library's checks, under the request's field names, and what the table can hold.</summary>
internal static class SecurityRuleChecks
{
    private const string LibraryWindowField = "rateLimit.window";
    private const string WindowField = "rateLimit.windowSeconds";
    private const string ConditionsField = "conditions";
    private const string RateLimitClientIpMessage = "A rate limit counts every client on its own. Use a custom rule to block or allow addresses.";
    private const string TooLongMessage = "Too many or too long values in total. Split the rule in two.";

    public static void Run<T>(ValidationContext<T> context, RuleDefinition rule)
    {
        var problems = RuleValidator.Validate(rule);
        foreach (var problem in problems)
            context.AddFailure(problem.Field == LibraryWindowField ? WindowField : problem.Field, problem.Message);
        if (rule.Kind == RuleKind.RateLimit) RefuseClientIp(context, rule);
        if (problems.Count == 0 && SecurityRuleMappings.Serialize(rule.Conditions).Length > SecurityRule.ConditionsMaxLength)
            context.AddFailure(ConditionsField, TooLongMessage);
    }

    /// <summary>On save only, not in the library: there it would switch off a rule that is stored already.</summary>
    private static void RefuseClientIp<T>(ValidationContext<T> context, RuleDefinition rule)
    {
        for (var g = 0; g < (rule.Conditions?.Count ?? 0); g++)
            for (var c = 0; c < (rule.Conditions![g]?.Count ?? 0); c++)
                if (rule.Conditions[g][c] is { Field: RuleField.ClientIp })
                    context.AddFailure($"{ConditionsField}[{g}][{c}].field", RateLimitClientIpMessage);
    }
}
