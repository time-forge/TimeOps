using TimeOps.Infra.Services.Apps;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>What a fetched Git path holds: a Helm chart (+ value files) or a YAML directory; anything else is refused.</summary>
public sealed class GitSourceLayoutTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("timeops-git-layout").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string path, string content = "x: 1")
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private GitSourceException Fails(IReadOnlyList<string>? valueFiles = null) =>
        Assert.Throws<GitSourceException>(() => GitSourceLayout.Read(_root, valueFiles ?? []));

    [Fact]
    public void Read_Chart_ValueFilesResolvedInOrder()
    {
        Write("Chart.yaml", "apiVersion: v2\nname: app\nversion: 0.1.0");
        Write("values-prod.yaml");
        Write("env/eu.yaml");

        var content = GitSourceLayout.Read(_root, ["values-prod.yaml", "env/eu.yaml"]);

        Assert.Equal(GitSourceKind.HelmChart, content.Kind);
        Assert.Equal([Path.Combine(_root, "values-prod.yaml"), Path.Combine(_root, "env", "eu.yaml")], content.ValueFiles);
        Assert.Null(content.Yaml);
    }

    [Theory]
    [InlineData("../outside.yaml")]
    [InlineData("/etc/passwd")]
    [InlineData("env/../../x.yaml")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Read_ValueFileOutsideTheChart_Refused(string file)
    {
        Write("Chart.yaml", "apiVersion: v2\nname: app\nversion: 0.1.0");
        Assert.Contains("outside", Fails([file]).Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Read_ChartYamlNestedTooDeep_Refused()
    {
        // SEC-57: Chart.yaml comes from the repository; deep nesting would overflow the stack while it is read.
        const int depth = Kubernetes.Manifests.YamlLimits.MaxDepth + 50;
        Write("Chart.yaml", "apiVersion: v2\nname: app\nversion: 0.1.0\nextra: " + new string('[', depth) + new string(']', depth));
        Fails();
    }

    [Fact]
    public void Read_MissingValueFile_Refused()
    {
        Write("Chart.yaml", "apiVersion: v2\nname: app\nversion: 0.1.0");
        Assert.Contains("values-missing.yaml", Fails(["values-missing.yaml"]).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ChartDependenciesNotVendored_Refused()
    {
        Write("Chart.yaml", "apiVersion: v2\nname: app\nversion: 0.1.0\ndependencies:\n  - name: redis\n    version: 1.0.0\n    repository: https://charts.example.com");
        Assert.Contains("charts/", Fails().Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ChartDependenciesVendored_Accepted()
    {
        Write("Chart.yaml", "apiVersion: v2\nname: app\nversion: 0.1.0\ndependencies:\n  - name: redis\n    version: 1.0.0\n    repository: https://charts.example.com");
        Write("charts/redis-1.0.0.tgz", "binary");
        Assert.Equal(GitSourceKind.HelmChart, GitSourceLayout.Read(_root, []).Kind);
    }

    [Theory]
    [InlineData("kustomization.yaml")]
    [InlineData("kustomization.yml")]
    [InlineData("Kustomization")]
    public void Read_Kustomize_RefusedClearly(string file)
    {
        Write(file, "resources: [a.yaml]");
        Write("a.yaml", "kind: ConfigMap");
        Assert.Contains("Kustomize", Fails().Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_YamlDirectory_FilesInNameOrder_NotRecursive()
    {
        Write("b.yml", "kind: B");
        Write("a.yaml", "kind: A");
        Write("README.md", "# not a manifest");
        Write("sub/c.yaml", "kind: C");

        var content = GitSourceLayout.Read(_root, []);

        Assert.Equal(GitSourceKind.YamlDirectory, content.Kind);
        Assert.Equal("kind: A\n---\nkind: B", content.Yaml);
    }

    [Fact]
    public void Read_YamlDirectoryWithValueFiles_Refused()
    {
        Write("a.yaml", "kind: A");
        Assert.Contains("Helm", Fails(["a.yaml"]).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_RootWithTrailingSeparator_ValueFilesStillInside()
    {
        Write("Chart.yaml", "apiVersion: v2\nname: app\nversion: 0.1.0");
        Write("values-prod.yaml");

        var content = GitSourceLayout.Read(_root + Path.DirectorySeparatorChar, ["values-prod.yaml"]);

        Assert.Equal([Path.Combine(_root, "values-prod.yaml")], content.ValueFiles);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Read_YamlNameIsADirectoryLink_Skipped()
    {
        // A *.yaml name that links to a directory is not a manifest file: it is not read (and never throws an IO error).
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        File.CreateSymbolicLink(Path.Combine(_root, "x.yaml"), "sub");
        Write("a.yaml", "kind: A");

        Assert.Equal("kind: A", GitSourceLayout.Read(_root, []).Yaml);
    }

    [Fact]
    public void Read_EmptyDirectory_Refused() => Assert.Contains("no Chart.yaml", Fails().Message, StringComparison.Ordinal);
}
