using System.Text.RegularExpressions;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Provisioning.Profiles;
using Xunit;

namespace TimeOps.IntegrationTests.Conventions;

/// <summary>
/// SEC-57: a YAML tree is built only by <see cref="YamlLimits.Load"/>; a <c>YamlStream</c> loaded anywhere else has no
/// depth limit (stack overflow, the process dies) and no alias limit.
/// </summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed partial class YamlLoadingTests
{
    // `new YamlStream(`, `new YamlStream {`, `YamlStream stream = new(` and YamlDotNet's `new Parser(` (what YamlLimits wraps).
    [GeneratedRegex(@"new\s+YamlStream\s*[({]|YamlStream\s+\w+\s*=\s*new\s*\(|new\s+(YamlDotNet\.Core\.)?Parser\s*\(")]
    private static partial Regex YamlTreeCreation();

    private const string SolutionFile = "TimeOps.slnx";
    private const string GuardFile = "YamlLimits.cs";

    [Fact]
    public void Source_CreatesYamlStreamsOnlyInYamlLimits()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(BackendRoot(), "Src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => Path.GetFileName(f) != GuardFile && YamlTreeCreation().IsMatch(File.ReadAllText(f)))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void ProfileParser_MaxDepth_IsTheYamlLimit() => Assert.Equal(YamlLimits.MaxDepth, ProfileParser.MaxDepth);

    private static string BackendRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, SolutionFile))) return dir.FullName;
        throw new InvalidOperationException($"{SolutionFile} not found above the test output.");
    }
}
