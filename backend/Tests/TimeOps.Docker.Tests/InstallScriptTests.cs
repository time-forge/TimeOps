using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>
/// <c>deploy/docker/install.sh</c> creates the shared network with the names of <see cref="DockerNetworks"/> (a shell script
/// cannot reference them): renaming one without the other fails here.
/// </summary>
public sealed class InstallScriptTests
{
    private const string InstallScript = "deploy/docker/install.sh";

    private static string Script()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, InstallScript);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new InvalidOperationException($"{InstallScript} not found above {AppContext.BaseDirectory}.");
    }

    [Fact]
    public void Install_CreatesTheSharedNetwork_OnlyWhenMissing_WithTheEngineNames()
    {
        var lines = Script().Replace("\\\n", " ", StringComparison.Ordinal).Split('\n').Select(l => l.Trim()).ToList();

        var line = Assert.Single(lines, l => l.StartsWith("docker network inspect", StringComparison.Ordinal));
        Assert.StartsWith($"docker network inspect {DockerNetworks.Shared} >/dev/null 2>&1 ||", line, StringComparison.Ordinal);
        Assert.Contains($"docker network create --driver {DockerNetworks.Driver} --label {DockerNetworks.OwnerLabel}={DockerNetworks.OwnerValue} {DockerNetworks.Shared}",
            line, StringComparison.Ordinal);
    }
}
