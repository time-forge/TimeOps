using TimeOps.Application.Common;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.SecurityRules;

public static class SecurityRuleErrors
{
    /// <summary>Stable error codes (part of the Api contract). Never change a value once released.</summary>
    public static class Codes
    {
        public const string NotFound = "SECURITY_RULE_NOT_FOUND";
        public const string NameTaken = "SECURITY_RULE_NAME_TAKEN";
        public const string LimitReached = "SECURITY_RULE_LIMIT_REACHED";
        public const string IsSystem = "SECURITY_RULE_IS_SYSTEM";
        public const string RateLimited = "SECURITY_RULE_RATE_LIMITED";
    }

    private const int TooManyRequests = 429;

    public static AppError NotFound(Guid ruleId) => AppError.NotFound(Codes.NotFound, $"Security rule '{ruleId}' was not found.");

    public static AppError NameTaken(string name) => AppError.Conflict(Codes.NameTaken, $"A security rule named '{name}' already exists.");

    public static AppError LimitReached =>
        AppError.Conflict(Codes.LimitReached, $"There are already {SecurityRule.MaxUserRules} security rules. Delete one first.");

    public static AppError SystemNotDeletable(string name) =>
        AppError.Conflict(Codes.IsSystem, $"'{name}' is a system rule: it cannot be deleted, only switched off.");

    public static AppError SystemConditionsFixed(string name) =>
        AppError.Conflict(Codes.IsSystem, $"'{name}' is a system rule: its conditions cannot change.");

    /// <summary>A request refused by a rule. The rule is only named in the log (<c>Retry-After</c> says how long to wait).</summary>
    public static AppError RateLimited =>
        AppError.WithStatus(TooManyRequests, Codes.RateLimited, "Too many requests from your network. Try again in a moment.");
}
