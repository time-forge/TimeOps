using Microsoft.Extensions.Options;
using TimeOps.Infra.Security;

namespace TimeOps.Api.Configs;

/// <summary>
/// The master key (`Encryption:MasterKey`), required on every Api: a missing or invalid key stops the start with what to
/// do (docs/superpowers/specs/2026-11-23-master-key-design.md).
/// </summary>
internal static class EncryptionConfig
{

    /// <summary>Environment variables of the <c>Encryption</c> section (<c>Encryption__MasterKey</c>).</summary>
    private const string EnvironmentPrefix = EncryptionOptions.Section + "__";

    /// <summary>
    /// Removes <c>Encryption__*</c> from this process's environment once the configuration has read it: processes the Api
    /// starts (helm, git) inherit the environment and must never see the master key.
    /// </summary>
    public static void ScrubProcessEnvironment()
    {
        foreach (var name in Environment.GetEnvironmentVariables().Keys.OfType<string>()
                     .Where(n => n.StartsWith(EnvironmentPrefix, StringComparison.OrdinalIgnoreCase)).ToList())
            Environment.SetEnvironmentVariable(name, null);
    }

    public static IServiceCollection AddTimeOpsEncryption(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EncryptionOptions>()
            .Bind(configuration.GetSection(EncryptionOptions.Section))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EncryptionOptions>, EncryptionOptionsValidator>();
        return services;
    }

    private sealed class EncryptionOptionsValidator : IValidateOptions<EncryptionOptions>
    {
        public ValidateOptionsResult Validate(string? name, EncryptionOptions options) =>
            options.Problem() is { } problem ? ValidateOptionsResult.Fail(problem) : ValidateOptionsResult.Success;
    }
}
