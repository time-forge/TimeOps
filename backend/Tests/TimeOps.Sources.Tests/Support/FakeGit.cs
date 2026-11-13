namespace TimeOps.Sources.Tests.Support;

/// <summary>
/// A <c>git</c> wrapper script: logs every call (arguments, and the GIT_* environment when asked), can fail or sleep
/// for calls whose arguments contain <see cref="FailWhen"/> / <see cref="SleepWhen"/>, otherwise runs the real git.
/// </summary>
public sealed class FakeGit
{
    private const string RealGit = "/usr/bin/env git";

    public FakeGit(string dir)
    {
        Dir = dir;
        Path = System.IO.Path.Combine(dir, "git");
        LogPath = System.IO.Path.Combine(dir, "git.log");
    }

    public string Dir { get; }
    public string Path { get; }
    public string LogPath { get; }

    /// <summary>A substring of the joined arguments that makes the call print <see cref="FailStderr"/> and exit 128.</summary>
    public string? FailWhen { get; set; }
    public string FailStderr { get; set; } = "fatal: failed";
    public string? SleepWhen { get; set; }
    public int SleepSeconds { get; set; } = 30;
    public bool LogEnvironment { get; set; }

    /// <summary>Extra lines run before the real git (e.g. <c>export HOME=...</c>).</summary>
    public string Prelude { get; set; } = "";

    public string Write()
    {
        var failFile = System.IO.Path.Combine(Dir, "fail-stderr.txt");
        File.WriteAllText(failFile, FailStderr);
        var script = $$"""
            #!/bin/sh
            args="$*"
            printf '%s\n' "ARGS $args" >> '{{LogPath}}'
            {{(LogEnvironment ? $"env | grep -E '^(GIT_|LC_ALL|HOME)' | sed 's/^/ENV /' >> '{LogPath}'" : "")}}
            {{(FailWhen is null ? "" : $"case \"$args\" in *'{FailWhen}'*) cat '{failFile}' >&2; exit 128;; esac")}}
            {{(SleepWhen is null ? "" : $"case \"$args\" in *'{SleepWhen}'*) sleep {SleepSeconds};; esac")}}
            {{Prelude}}
            exec {{RealGit}} "$@"
            """;
        File.WriteAllText(Path, script.Replace("\r\n", "\n"));
        File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return Path;
    }

    public string[] Calls() => File.Exists(LogPath)
        ? [.. File.ReadAllLines(LogPath).Where(l => l.StartsWith("ARGS ", StringComparison.Ordinal)).Select(l => l[5..])]
        : [];

    public string[] Environment() => File.Exists(LogPath)
        ? [.. File.ReadAllLines(LogPath).Where(l => l.StartsWith("ENV ", StringComparison.Ordinal)).Select(l => l[4..])]
        : [];
}
