using System.Globalization;
using Microsoft.AspNetCore.Http;
using TimeOps.Security.Network;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

/// <summary>
/// Applies the custom rules, then the rate limit rules to what they let through. Every matching rule of a kind is applied,
/// also after another one refused the request, so the order of the rules does not matter. The client is <c>RemoteIpAddress</c>: forwarded headers must be handled before.
/// </summary>
internal sealed class RuleMiddleware(Snapshot<RuleSet> rules, IRuleCounter counter, RuleLog log, SecurityRulesOptions options)
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (options.ExemptPaths.Contains(path))
        {
            await next(context);
            return;
        }

        var request = new RuleRequest(path, context.Request.Method, context.Connection.RemoteIpAddress);
        var set = rules.Value;
        if (await IsBlockedAsync(set, request, context.RequestAborted))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await options.OnBlocked(context);
            return;
        }

        var retryAfter = await CountAsync(set, request, context.RequestAborted);
        if (retryAfter is not { } wait)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        await options.OnRefused(context);
    }

    private async ValueTask<bool> IsBlockedAsync(RuleSet set, RuleRequest request, CancellationToken ct)
    {
        var blocked = false;
        foreach (var matcher in set.Custom)
        {
            if (!matcher.Matches(request)) continue;
            await log.MatchedAsync(matcher.Rule, ClientAddress.Key(request.ClientIp), ct);
            blocked |= matcher.Rule.Action == RuleAction.Block;
        }
        return blocked;
    }

    /// <summary>The longest wait among the rules that refuse the request; null when it may pass.</summary>
    private async ValueTask<TimeSpan?> CountAsync(RuleSet set, RuleRequest request, CancellationToken ct)
    {
        string? client = null;
        TimeSpan? retryAfter = null;

        foreach (var matcher in set.RateLimits)
        {
            if (matcher.Rule is not { RateLimit: { } limit } rule || !matcher.Matches(request)) continue;

            client ??= ClientAddress.Key(request.ClientIp);
            var count = await counter.CountAsync(rule, client, ct);
            if (count.Allowed) continue;

            await log.OverLimitAsync(rule, limit, client, ct);
            if (rule.Action == RuleAction.Block && (retryAfter is null || count.RetryAfter > retryAfter)) retryAfter = count.RetryAfter;
        }
        return retryAfter;
    }
}
