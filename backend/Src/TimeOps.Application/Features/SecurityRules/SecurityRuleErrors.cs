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
        public const string BlocksYou = "SECURITY_RULE_BLOCKS_YOU";
        public const string KindFixed = "SECURITY_RULE_KIND_FIXED";
        public const string RateLimited = "SECURITY_RULE_RATE_LIMITED";
        public const string Blocked = "SECURITY_RULE_BLOCKED";
    }

    private const int TooManyRequests = 429;

    public static AppError NotFound(Guid ruleId) => AppError.NotFound(Codes.NotFound, $"Security rule '{ruleId}' was not found.");

    public static AppError NameTaken(string name) => AppError.Conflict(Codes.NameTaken, $"A security rule named '{name}' already exists.");

    public static AppError LimitReached =>
        AppError.Conflict(Codes.LimitReached, $"There are already {SecurityRule.MaxUserRules} security rules of this kind. Delete one first.");

    public static AppError SystemNotDeletable(string name) =>
        AppError.Conflict(Codes.IsSystem, $"'{name}' is a system rule: it cannot be deleted, only switched off.");

    public static AppError SystemConditionsFixed(string name) =>
        AppError.Conflict(Codes.IsSystem, $"'{name}' is a system rule: its conditions cannot change.");

    /// <summary>The rule would refuse the requests its author needs to change it back (<see cref="OwnAccess"/>).</summary>
    public static AppError BlocksYou(string? address) => AppError.Conflict(Codes.BlocksYou,
        $"This rule would block you. TimeOps sees your address as {address ?? "unknown"}: change the rule so that it does not match it, or save it as Log only.");

    /// <summary>An update with a number of requests for a custom rule, or without one for a rate limit.</summary>
    public static AppError KindFixed =>
        AppError.Conflict(Codes.KindFixed, "The kind of a rule cannot change: only a rate limit rule has a number of requests.");

    /// <summary>A request refused by a custom rule. The rule is only named in the log.</summary>
    public static AppError Blocked => AppError.Forbidden(Codes.Blocked, "TimeOps does not accept this request from your network.");

    /// <summary>A request over a rate limit. The rule is only named in the log (<c>Retry-After</c> says how long to wait).</summary>
    public static AppError RateLimited =>
        AppError.WithStatus(TooManyRequests, Codes.RateLimited, "Too many requests from your network. Try again in a moment.");
}
