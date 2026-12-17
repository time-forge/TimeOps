using Microsoft.AspNetCore.Http;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

public sealed class SecurityRulesOptions
{
    /// <summary>Apply until the first load succeeds, so a start without the source is not a start without protection.</summary>
    public IReadOnlyList<RuleDefinition> InitialRules { get; set; } = [];

    /// <summary>How often the rules are read again, for changes made by another process.</summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Exact paths no rule applies to: health probes, whose failure would make an orchestrator restart the application.
    /// </summary>
    public ISet<string> ExemptPaths { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Writes the body of a request a custom rule refused. Status 403 is already set.</summary>
    public Func<HttpContext, Task> OnBlocked { get; set; } = _ => Task.CompletedTask;

    /// <summary>Writes the body of a request over a rate limit. Status 429 and <c>Retry-After</c> are already set.</summary>
    public Func<HttpContext, Task> OnRefused { get; set; } = _ => Task.CompletedTask;
}
