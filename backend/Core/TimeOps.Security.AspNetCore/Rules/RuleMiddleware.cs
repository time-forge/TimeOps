using System.Globalization;
using Microsoft.AspNetCore.Http;
using TimeOps.Security.Network;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

/// <summary>
/// Applies the rate limit rules. Every matching rule counts the request, also after another one refused it, so the order of
/// the rules does not matter. The client is <c>RemoteIpAddress</c>: forwarded headers must be handled before.
/// </summary>
internal sealed class RuleMiddleware(Snapshot<RuleSet> rules, IRuleCounter counter, RuleLog log, SecurityRulesOptions options)
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var retryAfter = options.ExemptPaths.Contains(path) ? null : await CountAsync(context, path);
        if (retryAfter is not { } wait)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        await options.OnRefused(context);
    }

    /// <summary>The longest wait among the rules that refuse the request; null when it may pass.</summary>
    private async ValueTask<TimeSpan?> CountAsync(HttpContext context, string path)
    {
        var address = context.Connection.RemoteIpAddress;
        var request = new RuleRequest(path, context.Request.Method, address);
        string? client = null;
        TimeSpan? retryAfter = null;

        foreach (var matcher in rules.Value.RateLimits)
        {
            if (matcher.Rule is not { RateLimit: { } limit } rule || !matcher.Matches(request)) continue;

            client ??= ClientAddress.Key(address);
            var count = await counter.CountAsync(rule, client, context.RequestAborted);
            if (count.Allowed) continue;

            await log.OverLimitAsync(rule, limit, client, context.RequestAborted);
            if (rule.Action == RuleAction.Block && (retryAfter is null || count.RetryAfter > retryAfter)) retryAfter = count.RetryAfter;
        }
        return retryAfter;
    }
}
