using System.Globalization;
using System.Text;

namespace TimeOps.Sources.Git;

/// <summary>What one git process runs with: its working directory, the repository it talks to and the credentials.</summary>
internal sealed record GitCall(string? WorkingDirectory, SourceLocation? Source, SourceCredentials Credentials);

/// <summary>
/// The fixed, isolated environment of every git process: no system or user configuration, no prompts, no credential
/// helper, only the allowed transports. A token travels only as a host-scoped <c>http.extraHeader</c> in
/// <c>GIT_CONFIG_*</c> variables: never in arguments, URLs or files.
/// </summary>
internal static class GitEnvironment
{
    public const string ConfigNoSystem = "GIT_CONFIG_NOSYSTEM";
    public const string ConfigGlobal = "GIT_CONFIG_GLOBAL";
    public const string TerminalPrompt = "GIT_TERMINAL_PROMPT";
    public const string AskPass = "GIT_ASKPASS";
    public const string SshAskPass = "SSH_ASKPASS";
    public const string AllowProtocol = "GIT_ALLOW_PROTOCOL";
    public const string Locale = "LC_ALL";
    public const string ConfigCount = "GIT_CONFIG_COUNT";
    public const string ConfigKeyFormat = "GIT_CONFIG_KEY_{0}";
    public const string ConfigValueFormat = "GIT_CONFIG_VALUE_{0}";

    private const string GitPrefix = "GIT_";
    private const string On = "1";
    private const string Off = "0";
    private const string CLocale = "C";
    private const string Empty = "";
    private const string CredentialHelper = "credential.helper";
    private const string FollowRedirects = "http.followRedirects";
    private const string FollowInitial = "initial";
    private const string AutoCrlf = "core.autocrlf";
    private const string False = "false";
    private const string ExtraHeaderFormat = "http.{0}://{1}/.extraHeader";
    private const string BasicPrefix = "Authorization: Basic ";
    private const string ProtocolSeparator = ":";

    public static IReadOnlyDictionary<string, string?> Build(SourcesOptions options, GitCall call, string emptyGlobalConfigPath, IReadOnlyDictionary<string, string>? inherited = null)
    {
        inherited ??= System.Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? Empty, StringComparer.Ordinal);
        var configs = new List<(string Key, string Value)>
        {
            (CredentialHelper, Empty),
            (FollowRedirects, FollowInitial),
            (AutoCrlf, False),
        };
        if (call is { Credentials: SourceCredentials.HttpsToken token, Source: { } source })
        {
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{token.EffectiveUsername(source.Host)}:{token.Token}"));
            configs.Add((string.Format(CultureInfo.InvariantCulture, ExtraHeaderFormat, source.Scheme, source.Host), BasicPrefix + basic));
        }

        // Every GIT_* variable of the host process is cleared (GIT_TRACE_CURL, GIT_CONFIG_PARAMETERS, GIT_DIR, ...): they
        // would bypass the isolation or write the Authorization header to a trace file.
        var env = inherited.Keys.Where(k => k.StartsWith(GitPrefix, StringComparison.Ordinal))
            .ToDictionary(k => k, string? (_) => null, StringComparer.Ordinal);
        env[ConfigNoSystem] = On;
        env[ConfigGlobal] = emptyGlobalConfigPath;
        env[TerminalPrompt] = Off;
        env[AskPass] = null;
        env[SshAskPass] = null;
        env[AllowProtocol] = string.Join(ProtocolSeparator, options.AllowedSchemes);
        env[Locale] = CLocale;
        env[ConfigCount] = configs.Count.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < configs.Count; i++)
        {
            env[string.Format(CultureInfo.InvariantCulture, ConfigKeyFormat, i)] = configs[i].Key;
            env[string.Format(CultureInfo.InvariantCulture, ConfigValueFormat, i)] = configs[i].Value;
        }
        return env;
    }
}
