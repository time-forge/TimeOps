using TimeOps.Application.Common;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.DomainNames;

/// <summary>Errors of base domains (spec 2026-12-07-base-domains-design).</summary>
public static class BaseDomainErrors
{
    public static class Codes
    {
        public const string NotFound = "BASE_DOMAIN_NOT_FOUND";
        public const string Invalid = "BASE_DOMAIN_INVALID";
        public const string Taken = "BASE_DOMAIN_TAKEN";
    }

    private const int BadRequest = 400;
    private const string NameField = "name";

    public static readonly string TooLongProblem =
        $"is longer than {BaseDomain.NameMaxLength} characters (an application label must fit in front)";

    public const string SslipProblem = "cannot be an sslip.io name (it already resolves on its own)";

    public static AppError NotFound(Guid id) => AppError.NotFound(Codes.NotFound, $"Base domain '{id}' was not found.");

    /// <summary>The name is refused; <c>details["name"]</c> says why.</summary>
    public static AppError Invalid(string problem) =>
        AppError.WithDetails(BadRequest, Codes.Invalid, $"The base domain {problem}.",
            new Dictionary<string, string[]> { [NameField] = [$"The base domain {problem}."] });

    public static AppError Taken(string name, string host) =>
        AppError.Conflict(Codes.Taken, $"{name} is already a base domain of Docker host '{host}'.");
}
