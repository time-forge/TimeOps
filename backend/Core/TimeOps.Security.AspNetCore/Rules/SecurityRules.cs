using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

public static class SecurityRules
{
    /// <summary>
    /// The application also registers its <see cref="IRuleSource"/>. After it saves a rule it calls
    /// <see cref="Snapshot{T}.ReloadAsync"/> on <c>Snapshot&lt;RuleSet&gt;</c>, so the change applies at once.
    /// </summary>
    /// <exception cref="ArgumentException">An option or an initial rule is invalid.</exception>
    public static IServiceCollection AddSecurityRules(this IServiceCollection services, Action<SecurityRulesOptions>? configure = null)
    {
        var options = new SecurityRulesOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.RefreshInterval, TimeSpan.Zero, nameof(options.RefreshInterval));
        var initial = RuleSet.Create(options.InitialRules, (rule, problems) => throw new ArgumentException(
            $"Initial rule {rule.Id} is invalid: {string.Join(" ", problems.Select(p => $"{p.Field}: {p.Message}"))}", nameof(configure)));

        services.AddSingleton(options);
        services.TryAddSingleton<IRuleCounter, InMemoryRuleCounter>();
        services.AddSingleton<RuleLoader>();
        services.AddSingleton<RuleLog>();
        services.AddSingleton<RuleMiddleware>();
        services.AddSingleton(provider => new Snapshot<RuleSet>(initial, provider.GetRequiredService<RuleLoader>().LoadAsync));
        services.AddHostedService<RuleRefresher>();
        return services;
    }

    /// <summary>After the forwarded headers (the client's address) and before anything that costs work.</summary>
    public static IApplicationBuilder UseSecurityRules(this IApplicationBuilder app)
    {
        var middleware = app.ApplicationServices.GetRequiredService<RuleMiddleware>();
        return app.Use(middleware.InvokeAsync);
    }
}
