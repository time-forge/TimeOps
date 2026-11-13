using System.Diagnostics;

namespace TimeOps.Sources.Tests.Support;

/// <summary>Builds a fixture repository with the real git (branch <c>main</c>), served over <c>file://</c>.</summary>
public sealed class GitRepoBuilder
{
    private GitRepoBuilder(string dir) => Dir = dir;

    public string Dir { get; }
    public string Url => new Uri(Dir).AbsoluteUri;

    public static GitRepoBuilder Create(string dir)
    {
        Directory.CreateDirectory(dir);
        var repo = new GitRepoBuilder(dir);
        repo.Git("init", "-q", "-b", "main");
        repo.Git("config", "user.name", "Test Author");
        repo.Git("config", "user.email", "test@example.com");
        repo.Git("config", "commit.gpgsign", "false");
        repo.Git("config", "tag.gpgsign", "false");
        return repo;
    }

    /// <summary>Writes the files (relative paths), stages everything and commits; returns the SHA.</summary>
    public string Commit(IReadOnlyDictionary<string, string> files, string message)
    {
        foreach (var (path, content) in files)
        {
            var full = Path.Combine(Dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        Git("add", "-A");
        Git("commit", "-q", "--allow-empty", "-m", message);
        return Head();
    }

    public void Symlink(string path, string target)
    {
        var full = Path.Combine(Dir, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.CreateSymbolicLink(full, target);
    }

    public void MakeExecutable(string path) =>
        File.SetUnixFileMode(Path.Combine(Dir, path), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    public void Branch(string name) => Git("branch", name);
    public void Checkout(string name) => Git("checkout", "-q", name);

    public void Tag(string name, bool annotated)
    {
        if (annotated) Git("tag", "-a", name, "-m", "tag " + name);
        else Git("tag", name);
    }

    public string Head() => Git("rev-parse", "HEAD").Trim();

    public string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = Dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error}");
        return output;
    }
}
