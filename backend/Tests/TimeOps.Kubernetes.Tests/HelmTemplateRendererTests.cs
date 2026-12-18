using TimeOps.Kubernetes.Rendering;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

/// <summary>The renderer against a fake helm script (Fixtures/fake-helm.sh), one wrapper per test (no shared env).</summary>
public sealed class HelmTemplateRendererTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-helm-test").FullName;
    private string LogPath => Path.Combine(_dir, "helm.log");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private HelmTemplateRenderer Renderer(int exit = 0, int sleepSeconds = 0, int timeoutSeconds = 30, string? stderr = null,
        long maxOutputBytes = HelmOptions.DefaultMaxOutputBytes, bool flood = false)
    {
        var stderrFile = Path.Combine(_dir, "stderr.txt");
        if (stderr is not null) File.WriteAllText(stderrFile, stderr);
        var fake = Path.Combine(AppContext.BaseDirectory, "Fixtures", "fake-helm.sh");
        var wrapper = Path.Combine(_dir, "helm");
        File.WriteAllText(wrapper,
            $"#!/bin/sh\nFAKE_HELM_LOG='{LogPath}' FAKE_HELM_EXIT={exit} FAKE_HELM_SLEEP={(sleepSeconds > 0 ? sleepSeconds : "")} FAKE_HELM_STDERR_FILE='{(stderr is null ? "" : stderrFile)}' FAKE_HELM_FLOOD={(flood ? "1" : "")} exec sh '{fake}' \"$@\"\n");
        File.SetUnixFileMode(wrapper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new HelmTemplateRenderer(new HelmOptions { HelmPath = wrapper, TimeoutSeconds = timeoutSeconds, MaxOutputBytes = maxOutputBytes });
    }

    private static RenderRequest Repo(string? values = "replicaCount: 2") =>
        new(ChartSourceType.HelmRepo, "web", "apps", "https://charts.example", "nginx", "15.0.0", values, null, "v1.37.1");

    private string[] Log() => File.ReadAllLines(LogPath);

    [Fact]
    public async Task Render_HelmRepo_PassesExpectedArgs_AndParses()
    {
        var result = await Renderer().RenderAsync(Repo(), Ct);

        var args = Log().TakeWhile(l => !l.StartsWith("FILE ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["template", "web", "nginx", "--repo", "https://charts.example", "--version", "15.0.0", "-n", "apps", "-f"],
            args[..10]);
        Assert.Equal(["--include-crds", "--kube-version", "v1.37.1"], args[11..]);
        Assert.DoesNotContain("--skip-schema-validation", args);
        Assert.Equal(["ConfigMap", "Deployment"], result.Manifests.Select(m => m.Kind));
    }

    [Fact]
    public async Task Render_Oci_UsesReferenceWithoutRepo()
    {
        var request = new RenderRequest(ChartSourceType.Oci, "web", "apps", null, "oci://reg.example/charts/nginx", "1.0.0", null, null, null);

        await Renderer().RenderAsync(request, Ct);

        var args = Log();
        Assert.Equal(["template", "web", "oci://reg.example/charts/nginx", "--version", "1.0.0"], args[..5]);
        Assert.DoesNotContain("--repo", args);
        Assert.DoesNotContain("--kube-version", args);
    }

    [Fact]
    public async Task Render_LocalChart_PathWithoutRepoOrVersion_ValueFilesBeforeAppValues()
    {
        var chart = Directory.CreateDirectory(Path.Combine(_dir, "chart")).FullName;
        var prod = Path.Combine(chart, "values-prod.yaml");
        var region = Path.Combine(chart, "values-eu.yaml");
        var request = new RenderRequest(ChartSourceType.LocalChart, "web", "apps", null, chart, null, "replicaCount: 2", null, "v1.37.1",
            ValueFiles: [prod, region]);

        await Renderer().RenderAsync(request, Ct);

        var args = Log().TakeWhile(l => !l.StartsWith("FILE ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["template", "web", chart, "-n", "apps", "-f", prod, "-f", region, "-f"], args[..10]);
        Assert.DoesNotContain("--repo", args);
        Assert.DoesNotContain("--version", args);
        // A repository's chart may carry values.schema.json with $ref to URLs or files: never resolved on this host.
        Assert.Contains("--skip-schema-validation", args);
        // The application's values come last: they win over the repository's value files.
        Assert.Equal("VALUES replicaCount: 2", Log().Last(l => l.StartsWith("VALUES ", StringComparison.Ordinal)));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_ValuesFile_IsPrivateAndDeleted()
    {
        await Renderer().RenderAsync(Repo(), Ct);

        var log = Log();
        Assert.Contains("MODE 600", log);
        Assert.Contains("VALUES replicaCount: 2", log);
        var file = log.Single(l => l.StartsWith("FILE ", StringComparison.Ordinal))[5..];
        Assert.False(File.Exists(file));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_HelmFails_ThrowsWithStderr_WithoutValues()
    {
        var error = await Assert.ThrowsAsync<RenderException>(() => Renderer(exit: 1).RenderAsync(Repo("password: s3cr3t"), Ct));

        Assert.Contains("chart \"x\" not found", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cr3t", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_HelmFails_ValueAtTheCut_MaskedBeforeTruncation()
    {
        const string value = "hunter2-very-secret";
        // The value starts 5 characters before the 2000-character cut: truncating first would leave "hunte" unmasked.
        var stderr = "Error: " + new string('x', 2000 - "Error: ".Length - 5) + value;
        var request = Repo($"password: {value}") with { SensitiveValues = [value] };

        var error = await Assert.ThrowsAsync<RenderException>(() => Renderer(exit: 1, stderr: stderr).RenderAsync(request, Ct));

        Assert.DoesNotContain("hunte", error.Message, StringComparison.Ordinal);
    }

    /// <summary>helm would read these as options (<c>--set-file</c> prints a file of this host) or as a place outside the repository.</summary>
    [Theory]
    [InlineData("--set-file=leak=/etc/passwd")]
    [InlineData("--post-renderer=/tmp/x")]
    [InlineData("-f")]
    [InlineData("nginx; id")]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("nginx\n")]
    [InlineData("nginx\n--debug")]
    [InlineData("/etc")]
    [InlineData("../chart")]
    [InlineData("a/../../chart")]
    [InlineData("https://evil.example/chart.tgz")]
    [InlineData("")]
    [InlineData(null)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_HostileChartOfAHelmRepository_ThrowsBeforeHelmRuns(string? chart)
    {
        await Assert.ThrowsAsync<RenderException>(() => Renderer().RenderAsync(Repo() with { Chart = chart }, Ct));

        Assert.False(File.Exists(LogPath));
    }

    [Theory]
    [InlineData(ChartSourceType.Oci, "web", "--set-file=leak=/etc/passwd")]
    [InlineData(ChartSourceType.LocalChart, "web", "--set-file=leak=/etc/passwd")]
    [InlineData(ChartSourceType.HelmRepo, "--debug", "nginx")]
    [InlineData(ChartSourceType.Oci, "--debug", "oci://reg.example/charts/nginx")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_OptionAsChartOrReleaseName_ThrowsBeforeHelmRuns(ChartSourceType source, string releaseName, string chart)
    {
        await Assert.ThrowsAsync<RenderException>(() =>
            Renderer().RenderAsync(Repo() with { Source = source, ReleaseName = releaseName, Chart = chart }, Ct));

        Assert.False(File.Exists(LogPath));
    }

    [Theory]
    [InlineData(ChartSourceType.Oci, null, "/etc/charts/nginx")]
    [InlineData(ChartSourceType.Oci, null, "https://evil.example/chart.tgz")]
    [InlineData(ChartSourceType.Oci, null, null)]
    [InlineData(ChartSourceType.HelmRepo, "file:///etc", "nginx")]
    [InlineData(ChartSourceType.HelmRepo, "/etc/charts", "nginx")]
    [InlineData(ChartSourceType.HelmRepo, null, "nginx")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_SourceWithAnotherScheme_ThrowsBeforeHelmRuns(ChartSourceType source, string? repoUrl, string? chart)
    {
        await Assert.ThrowsAsync<RenderException>(() =>
            Renderer().RenderAsync(Repo() with { Source = source, RepoUrl = repoUrl, Chart = chart }, Ct));

        Assert.False(File.Exists(LogPath));
    }

    [Theory]
    [InlineData("nginx")]
    [InlineData("kube-prometheus-stack")]
    [InlineData("My_chart.v2")]
    [InlineData("team/web")]
    public void ChartName_OfARepository_IsValid(string chart) => Assert.True(ChartRules.IsValidName(chart));

    [Fact]
    public async Task Render_HelmMissing_ThrowsClearMessage()
    {
        var renderer = new HelmTemplateRenderer(new HelmOptions { HelmPath = "/nonexistent/helm" });

        var error = await Assert.ThrowsAsync<RenderException>(() => renderer.RenderAsync(Repo(), Ct));

        Assert.Equal("helm not found: /nonexistent/helm (Kubernetes:HelmPath)", error.Message);
    }

    [Fact]
    public async Task Render_Yaml_ParsesWithoutHelm()
    {
        var renderer = new HelmTemplateRenderer(new HelmOptions { HelmPath = "/nonexistent/helm" });
        var request = new RenderRequest(ChartSourceType.Yaml, "web", "apps", null, null, null, null,
            "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: a }", null);

        var result = await renderer.RenderAsync(request, Ct);

        Assert.Equal("ConfigMap", Assert.Single(result.Manifests).Kind);
    }

    [Fact]
    public async Task Render_Timeout_Throws()
    {
        var error = await Assert.ThrowsAsync<RenderException>(() => Renderer(sleepSeconds: 5, timeoutSeconds: 1).RenderAsync(Repo(), Ct));

        Assert.Contains("timed out", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_InvalidOutput_Throws()
    {
        var request = new RenderRequest(ChartSourceType.Yaml, "web", "apps", null, null, null, null, "kind: [", null);

        await Assert.ThrowsAsync<RenderException>(() => new HelmTemplateRenderer(new HelmOptions()).RenderAsync(request, Ct));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_OutputOverTheLimit_FailsWithoutKeepingIt()
    {
        // SEC-57: a chart decides how much helm prints; the render must not hold it all in memory.
        var error = await Assert.ThrowsAsync<RenderException>(() => Renderer(maxOutputBytes: 100).RenderAsync(Repo(), Ct));

        Assert.Equal("the chart rendered more than 100 bytes", error.Message);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Render_OutputWithoutEnd_StopsHelmAtTheLimit()
    {
        var started = DateTime.UtcNow;

        var error = await Assert.ThrowsAsync<RenderException>(() =>
            Renderer(timeoutSeconds: 20, maxOutputBytes: 1_000_000, flood: true).RenderAsync(Repo(), Ct));

        Assert.Equal("the chart rendered more than 1000000 bytes", error.Message);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), "helm was not stopped at the limit");
    }
}
