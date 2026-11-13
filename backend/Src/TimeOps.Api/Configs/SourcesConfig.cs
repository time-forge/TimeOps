using Microsoft.Extensions.Options;
using TimeOps.Sources;

namespace TimeOps.Api.Configs;

internal static class SourcesConfig
{
    /// <summary>Default cache root under the content root (next to the SQLite file).</summary>
    public const string DefaultCacheDirectory = "data/sources";

    /// <summary>Options of the source engine (section <c>Sources</c>); the engine itself is registered by Infra.</summary>
    public static IServiceCollection AddTimeOpsSources(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SourcesOptions>()
            .Bind(configuration.GetSection(SourcesOptions.Section))
            .PostConfigure<IHostEnvironment>((options, host) =>
            {
                var directory = string.IsNullOrWhiteSpace(options.CacheDirectory) ? DefaultCacheDirectory : options.CacheDirectory;
                options.CacheDirectory = Path.GetFullPath(directory, host.ContentRootPath);
                options.AllowedSchemes = [.. options.AllowedSchemes.Distinct(StringComparer.Ordinal)];
            })
            .Services.AddSingleton<IValidateOptions<SourcesOptions>, SourcesOptionsValidator>();
        services.AddOptions<SourcesOptions>().ValidateOnStart();
        return services;
    }

    /// <summary>Bad configuration fails at startup with the engine's own message.</summary>
    private sealed class SourcesOptionsValidator : IValidateOptions<SourcesOptions>
    {
        public ValidateOptionsResult Validate(string? name, SourcesOptions options) =>
            options.Validate() is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
    }
}
