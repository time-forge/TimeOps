namespace TimeOps.Sources.Cache;

/// <summary>
/// Directory layout under <see cref="SourcesOptions.CacheDirectory"/>:
/// <c>repos/&lt;key&gt;/</c> bare repository (+ <c>.timeops</c> info), <c>repos/&lt;key&gt;.lock</c>, and
/// <c>work/&lt;kind&gt;-&lt;id&gt;/</c> snapshots (<c>.owner</c> + <c>src/</c>).
/// </summary>
internal static class CacheLayout
{
    public const string Repos = "repos";
    public const string Work = "work";
    public const string Info = ".timeops";
    public const string LockSuffix = ".lock";
    public const string Src = "src";
    public const string OwnerFile = ".owner";
    public const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Creates the root (0700) when missing and returns it.</summary>
    public static string EnsureRoot(SourcesOptions options)
    {
        var root = options.CacheDirectory;
        if (!Directory.Exists(root)) Directory.CreateDirectory(root, PrivateDirectory);
        return root;
    }

    public static string ReposDir(SourcesOptions options) => Path.Combine(options.CacheDirectory, Repos);
    public static string WorkRoot(SourcesOptions options) => Path.Combine(options.CacheDirectory, Work);
    public static string RepoDir(SourcesOptions options, string key) => Path.Combine(ReposDir(options), key);
    public static string LockFile(SourcesOptions options, string key) => RepoDir(options, key) + LockSuffix;
    public static string WorkDir(SourcesOptions options, WorkOwner owner) => Path.Combine(WorkRoot(options), owner.DirectoryName);

    /// <summary>Creates a directory under the root with mode 0700 (parents included).</summary>
    public static string EnsurePrivateDirectory(SourcesOptions options, string path)
    {
        EnsureRoot(options);
        Directory.CreateDirectory(path, PrivateDirectory);
        return path;
    }
}
