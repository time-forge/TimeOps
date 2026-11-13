namespace TimeOps.Sources;

/// <summary>
/// Linux and macOS only (decided 2026-11-12). Windows needs its own handling of symlinks, file names, long paths, file
/// modes and read-only pack files; it is planned with desktop packaging (docs/roadmap.md).
/// </summary>
internal static class PlatformGuard
{
    private const string WindowsMessage = "Sources are not supported on Windows yet.";

    public static void EnsureSupported()
    {
        if (OperatingSystem.IsWindows()) throw new SourceException(SourceErrorKind.NotSupported, WindowsMessage);
    }
}
