using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CliWrap;
using CliWrap.Buffered;

namespace TimeOps.Sources.Git;

/// <summary>Runs the git binary (no shell) in the isolated environment, with a timeout; failures become <see cref="SourceException"/>.</summary>
internal sealed partial class GitRunner(SourcesOptions options)
{
    public const string EmptyGlobalConfigName = "gitconfig-empty";
    private const int MaxErrorLength = 2000;
    private static readonly Version MinimumVersion = new(2, 32);
    private const string MissingFormat = "git not found: {0} (Sources:GitPath)";
    private const string TimedOutFormat = "git timed out after {0}s";
    private const string FailedFormat = "git failed ({0}): {1}";
    private const string VersionArgument = "--version";
    private const string UnsupportedVersionFormat = "git {0} or newer is required (found: {1}).";

    private readonly SemaphoreSlim _versionLock = new(1, 1);
    private bool _versionChecked;

    [GeneratedRegex(@"git version (\d+)\.(\d+)")]
    private static partial Regex VersionPattern();

    public static bool IsSupportedVersion(string versionOutput)
    {
        var match = VersionPattern().Match(versionOutput);
        if (!match.Success) return false;
        var version = new Version(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
        return version >= MinimumVersion;
    }

    /// <summary>Once per runner: git present and new enough (<c>GIT_CONFIG_GLOBAL</c> needs 2.32).</summary>
    public async Task EnsureVersionAsync(CancellationToken ct)
    {
        if (_versionChecked) return;
        await _versionLock.WaitAsync(ct);
        try
        {
            if (_versionChecked) return;
            var output = await RunAsync([VersionArgument], new GitCall(null, null, SourceCredentials.None), ct);
            if (!IsSupportedVersion(output))
                throw new SourceException(SourceErrorKind.NotSupported,
                    string.Format(CultureInfo.InvariantCulture, UnsupportedVersionFormat, MinimumVersion, output.Trim()));
            _versionChecked = true;
        }
        finally
        {
            _versionLock.Release();
        }
    }

    /// <summary>Runs git and returns stdout.</summary>
    public async Task<string> RunAsync(IReadOnlyList<string> args, GitCall call, CancellationToken ct)
    {
        var stdout = new StringBuilder();
        await ExecuteAsync(args, call, PipeTarget.ToStringBuilder(stdout, Encoding.UTF8), throwOnError: true, ct);
        return stdout.ToString();
    }

    /// <summary>Runs git for its exit code only (e.g. <c>cat-file -e</c>); a missing binary or a timeout still throws.</summary>
    public async Task<bool> TryRunAsync(IReadOnlyList<string> args, GitCall call, CancellationToken ct) =>
        await ExecuteAsync(args, call, PipeTarget.Null, throwOnError: false, ct);

    /// <summary>Runs git and streams stdout to <paramref name="readStdout"/> (e.g. <c>git archive</c> into a tar reader).</summary>
    public Task RunPipedAsync(IReadOnlyList<string> args, GitCall call, Func<Stream, CancellationToken, Task> readStdout, CancellationToken ct) =>
        ExecuteAsync(args, call, PipeTarget.Create(readStdout), throwOnError: true, ct);

    private async Task<bool> ExecuteAsync(IReadOnlyList<string> args, GitCall call, PipeTarget stdout, bool throwOnError, CancellationToken ct)
    {
        var mask = new SecretMask(call.Credentials);
        var env = GitEnvironment.Build(options, call, EnsureEmptyGlobalConfig());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.CommandTimeoutSeconds));
        var stderr = new StringBuilder();
        CommandResult result;
        try
        {
            var command = Cli.Wrap(options.GitPath)
                .WithArguments(args)
                .WithEnvironmentVariables(env)
                .WithStandardOutputPipe(stdout)
                .WithStandardErrorPipe(PipeTarget.ToStringBuilder(stderr, Encoding.UTF8))
                .WithValidation(CommandResultValidation.None);
            if (call.WorkingDirectory is not null) command = command.WithWorkingDirectory(call.WorkingDirectory);
            result = await command.ExecuteAsync(timeout.Token);
        }
        catch (Win32Exception error)
        {
            throw new SourceException(SourceErrorKind.GitMissing, string.Format(CultureInfo.InvariantCulture, MissingFormat, options.GitPath), error);
        }
        catch (OperationCanceledException error) when (!ct.IsCancellationRequested)
        {
            throw new SourceException(SourceErrorKind.TimedOut, string.Format(CultureInfo.InvariantCulture, TimedOutFormat, options.CommandTimeoutSeconds), error);
        }

        if (result.ExitCode == 0) return true;
        if (!throwOnError) return false;
        var text = mask.Mask(stderr.ToString().Trim());
        var kind = GitErrorClassifier.Classify(text);
        if (text.Length > MaxErrorLength) text = text[..MaxErrorLength];
        throw new SourceException(kind, string.Format(CultureInfo.InvariantCulture, FailedFormat, result.ExitCode, text));
    }

    /// <summary>The empty file <c>GIT_CONFIG_GLOBAL</c> points at, inside the cache root (created 0700).</summary>
    private string EnsureEmptyGlobalConfig()
    {
        var path = Path.Combine(Cache.CacheLayout.EnsureRoot(options), EmptyGlobalConfigName);
        if (!File.Exists(path) || new FileInfo(path).Length > 0) File.WriteAllText(path, "");
        return path;
    }
}
