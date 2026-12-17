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

/// <summary>The kind of a rule never changes; there is one so far.</summary>
public sealed class UpdateSecurityRuleRequestValidator : AbstractValidator<UpdateSecurityRuleRequest>
{
    public UpdateSecurityRuleRequestValidator() =>
        RuleFor(x => x).Custom((request, context) => SecurityRuleChecks.Run(context, request.ToDefinition(RuleKind.RateLimit)));
}

/// <summary>The library's checks, under the request's field names, and what the table can hold.</summary>
internal static class SecurityRuleChecks
{
    private const string LibraryWindowField = "rateLimit.window";
    private const string WindowField = "rateLimit.windowSeconds";
    private const string ConditionsField = "conditions";
    private const string TooLongMessage = "Too many or too long values in total. Split the rule in two.";

    public static void Run<T>(ValidationContext<T> context, RuleDefinition rule)
    {
        var problems = RuleValidator.Validate(rule);
        foreach (var problem in problems)
            context.AddFailure(problem.Field == LibraryWindowField ? WindowField : problem.Field, problem.Message);
        if (problems.Count == 0 && SecurityRuleMappings.Serialize(rule.Conditions).Length > SecurityRule.ConditionsMaxLength)
            context.AddFailure(ConditionsField, TooLongMessage);
    }
}
