using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Options;
using TimeOps.Infra.Security;

namespace TimeOps.Api.Configs;

/// <summary>
/// The master key (`Encryption:MasterKey` / `Encryption:MasterKeyFile`), required on every Api: a missing or invalid
/// key stops the start with what to do (docs/superpowers/specs/2026-11-23-master-key-design.md).
/// </summary>
internal static class EncryptionConfig
{
    private const string AppSettingsPrefix = "appsettings.";
    private const string JsonSuffix = ".json";
    private const string LocalJsonSuffix = ".local.json";

    public static IServiceCollection AddTimeOpsEncryption(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EncryptionOptions>()
            .Bind(configuration.GetSection(EncryptionOptions.Section))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EncryptionOptions>, EncryptionOptionsValidator>();
        return services;
    }

    /// <summary>
    /// Loads `appsettings.{Environment}.local.json` (optional, ignored by Git) right after `appsettings.{Environment}.json`,
    /// so a developer's master key never goes into a committed file and environment variables still win over it.
    /// </summary>
    public static void AddLocalSettingsFile(this IConfigurationManager configuration, IHostEnvironment environment)
    {
        var environmentFile = AppSettingsPrefix + environment.EnvironmentName + JsonSuffix;
        var local = new JsonConfigurationSource
        {
            Path = AppSettingsPrefix + environment.EnvironmentName + LocalJsonSuffix,
            Optional = true,
            ReloadOnChange = false,
            FileProvider = environment.ContentRootFileProvider,
        };

        var sources = configuration.Sources;
        var after = sources.Select((source, index) => (source, index))
            .LastOrDefault(s => s.source is JsonConfigurationSource json && json.Path == environmentFile);
        sources.Insert(after.source is null ? sources.Count : after.index + 1, local);
    }

    private sealed class EncryptionOptionsValidator : IValidateOptions<EncryptionOptions>
    {
        public ValidateOptionsResult Validate(string? name, EncryptionOptions options) =>
            options.Problem() is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
    }
}
