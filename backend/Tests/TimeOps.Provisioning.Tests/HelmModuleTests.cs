using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Provisioning.Modules;
using TimeOps.Provisioning.Profiles;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class HelmModuleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly HelmModule Module = new();

    private const string Deployed =
        """{"name":"web","chart":"nginx","version":"15.0.0","namespace":"apps","revision":1,"status":"deployed"}""";

    private static object Args(params (string, object?)[] values) => Module.ParseArgs(ModuleTestArgs.Of(HelmModule.ModuleName, values));

    private static object Web(params (string, object?)[] extra) =>
        Args([("name", "web"), ("namespace", "apps"), ("chart_ref", "bitnami/nginx"), ("chart_version", "15.0.0"), .. extra]);

    private static string Read(string metadata, string values) => metadata + "\n" + values + "\n";

    private static JsonNode? ValuesSent(FakeModuleShell shell) =>
        JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(
            shell.Calls.Single(c => c.Phase == HelmModule.Phases.Apply).Env[HelmModule.ValuesVariable])));

    /// <summary>Module arguments as the profile parser produces them (scalar style kept).</summary>
    private static object ParseFromYaml(string module)
    {
        var yaml = $$"""
            apiVersion: timeops/v1
            kind: Profile
            metadata: { name: t }
            spec:
              steps:
                - name: S
                  module:
            {{module}}
            """;
        return ProfileParser.Parse(yaml, "t.yaml").Steps[0].Module!.Args;
    }

    [Fact]
    public void ParseArgs_AcceptsAliases()
    {
        var args = (HelmModule.Args)Args(("release_name", "web"), ("release_namespace", "apps"), ("chart_ref", "bitnami/nginx"),
            ("release_state", "present"), ("release_values", new Dictionary<object, object?>()));

        Assert.Equal("web", args.Name);
        Assert.Equal("apps", args.Namespace);
    }

    [Theory]
    [InlineData("set_values")]
    [InlineData("post_renderer")]
    public void ParseArgs_UnsupportedArgument_IsRejected(string name) =>
        Assert.Throws<ProfileFormatException>(() => Web((name, "x")));

    [Fact]
    public void ParseArgs_ChartRefMissingForPresent_IsRejected() =>
        Assert.Throws<ProfileFormatException>(() => Args(("name", "web"), ("namespace", "apps")));

    [Fact]
    public void ParseArgs_NameAndAlias_IsRejected() =>
        Assert.Throws<ProfileFormatException>(() => Web(("release_name", "other")));

    [Fact]
    public void ParseArgs_BadTimeout_IsRejected() =>
        Assert.Throws<ProfileFormatException>(() => Web(("timeout", "five minutes")));

    [Fact]
    public void ParseArgs_ValuesNotAMapping_IsRejected() =>
        Assert.Throws<ProfileFormatException>(() => Web(("values", "replicaCount: 1")));

    [Fact]
    public async Task Missing_Plan_WouldInstall_WithoutApplying()
    {
        var shell = new FakeModuleShell().On(HelmModule.Phases.Read, 0, "absent\n");

        var result = await Module.ExecuteAsync(Web(), ModuleTestArgs.Expand(), shell, checkMode: true, Ct);

        Assert.True(result.Changed);
        Assert.Equal("install web (bitnami/nginx 15.0.0) in apps", result.Diff);
        Assert.Equal([HelmModule.Phases.Read], shell.Phases);
    }

    [Fact]
    public async Task Missing_Apply_InstallsAndVerifies()
    {
        var shell = new FakeModuleShell()
            .On(HelmModule.Phases.Read, 0, "absent\n")
            .On(HelmModule.Phases.Read, 0, Read(Deployed, "null"))
            .On(HelmModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Web(("create_namespace", true), ("wait", true)), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.True(result.Changed);
        var apply = shell.Calls.Single(c => c.Phase == HelmModule.Phases.Apply).Env;
        Assert.Equal("web", apply[HelmModule.NameVariable]);
        Assert.Equal("apps", apply[HelmModule.NamespaceVariable]);
        Assert.Equal("bitnami/nginx", apply[HelmModule.ChartVariable]);
        Assert.Equal("15.0.0", apply[HelmModule.VersionVariable]);
        Assert.Equal("true", apply[HelmModule.CreateNamespaceVariable]);
        Assert.Equal("true", apply[HelmModule.WaitVariable]);
        Assert.Equal("5m0s", apply[HelmModule.TimeoutVariable]);
        Assert.Equal("{}", ValuesSent(shell)!.ToJsonString());
    }

    [Fact]
    public async Task SameChartAndValues_NotChanged()
    {
        var shell = new FakeModuleShell().On(HelmModule.Phases.Read, 0, Read(Deployed, """{"replicaCount":2}"""));
        var args = ParseFromYaml("""
                      helm: { name: web, namespace: apps, chart_ref: bitnami/nginx, chart_version: 15.0.0, values: { replicaCount: 2 } }
            """);

        var result = await Module.ExecuteAsync(args, ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
        Assert.DoesNotContain(HelmModule.Phases.Apply, shell.Phases);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherVersionValuesAndStatus_AreAllInTheDiff_WithoutValueContents()
    {
        var failed = Deployed.Replace("deployed", "failed", StringComparison.Ordinal);
        var shell = new FakeModuleShell().On(HelmModule.Phases.Read, 0, Read(failed, """{"password":"old-secret"}"""));
        var args = ParseFromYaml("""
                      helm: { name: web, namespace: apps, chart_ref: bitnami/nginx, chart_version: 16.1.0, values: { password: new-secret } }
            """);

        var result = await Module.ExecuteAsync(args, ModuleTestArgs.Expand(), shell, checkMode: true, Ct);

        Assert.Equal("upgrade web: chart 15.0.0 → 16.1.0, values changed, status failed", result.Diff);
        Assert.DoesNotContain("secret", result.Diff, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoChartVersion_DoesNotCompareTheVersion()
    {
        var shell = new FakeModuleShell().On(HelmModule.Phases.Read, 0, Read(Deployed, "null"));

        var result = await Module.ExecuteAsync(Args(("name", "web"), ("namespace", "apps"), ("chart_ref", "bitnami/nginx")),
            ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
    }

    [Fact]
    public async Task Values_KeepYamlTypes_AndExpandInputs()
    {
        const string expected =
            """{"replicaCount":2,"enabled":true,"ratio":0.5,"tag":"1.10","port":"8080","empty":null,"host":"example.com","list":["a",3]}""";
        var shell = new FakeModuleShell()
            .On(HelmModule.Phases.Read, 0, "absent\n")
            .On(HelmModule.Phases.Read, 0, Read(Deployed, expected))
            .On(HelmModule.Phases.Apply, 0);
        var args = ParseFromYaml("""
                      helm:
                        name: web
                        namespace: apps
                        chart_ref: bitnami/nginx
                        values:
                          replicaCount: 2
                          enabled: true
                          ratio: 0.5
                          tag: "1.10"
                          port: "8080"
                          empty: null
                          host: $TIMEOPS_INPUT_HOST
                          list: [a, 3]
            """);

        await Module.ExecuteAsync(args, ModuleTestArgs.Expand(("TIMEOPS_INPUT_HOST", "example.com")), shell, false, Ct);

        Assert.Equal(expected, ValuesSent(shell)!.ToJsonString());
    }

    [Fact]
    public async Task Absent_UninstallsAndVerifies()
    {
        var shell = new FakeModuleShell()
            .On(HelmModule.Phases.Read, 0, Read(Deployed, "null"))
            .On(HelmModule.Phases.Read, 0, "absent\n")
            .On(HelmModule.Phases.Uninstall, 0);

        var result = await Module.ExecuteAsync(Args(("name", "web"), ("namespace", "apps"), ("state", "absent")),
            ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.True(result.Changed);
        Assert.Equal("uninstall web from apps", result.Diff);
    }

    [Fact]
    public async Task Absent_KeptHistory_CountsAsAbsent()
    {
        var uninstalled = Deployed.Replace("deployed", "uninstalled", StringComparison.Ordinal);
        var shell = new FakeModuleShell().On(HelmModule.Phases.Read, 0, Read(uninstalled, "null"));

        var result = await Module.ExecuteAsync(Args(("name", "web"), ("namespace", "apps"), ("state", "absent")),
            ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
    }

    [Fact]
    public async Task StillFailedAfterApply_Fails()
    {
        var failed = Deployed.Replace("deployed", "failed", StringComparison.Ordinal);
        var shell = new FakeModuleShell()
            .On(HelmModule.Phases.Read, 0, Read(failed, "null"))
            .On(HelmModule.Phases.Apply, 0);

        await Assert.ThrowsAsync<ModuleFailedException>(() => Module.ExecuteAsync(Web(), ModuleTestArgs.Expand(), shell, false, Ct));
    }

    [Fact]
    public async Task HelmMissing_Fails()
    {
        var shell = new FakeModuleShell().On(HelmModule.Phases.Read, HelmModule.HelmMissingExit);

        var error = await Assert.ThrowsAsync<ModuleFailedException>(() => Module.ExecuteAsync(Web(), ModuleTestArgs.Expand(), shell, false, Ct));

        Assert.Contains("helm is not installed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidReleaseName_Fails()
    {
        var shell = new FakeModuleShell();

        await Assert.ThrowsAsync<ModuleFailedException>(() => Module.ExecuteAsync(
            Args(("name", "$TIMEOPS_INPUT_NAME"), ("namespace", "apps"), ("chart_ref", "bitnami/nginx")),
            ModuleTestArgs.Expand(("TIMEOPS_INPUT_NAME", "Web_App")), shell, false, Ct));
        Assert.Empty(shell.Calls);
    }

    [Theory]
    [InlineData("--set-file=leak=/etc/passwd")]
    [InlineData("-f")]
    [InlineData("nginx; id")]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("nginx\n--debug")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task HostileChartRefFromInput_FailsBeforeAnyCommand(string chart)
    {
        var shell = new FakeModuleShell();

        await Assert.ThrowsAsync<ModuleFailedException>(() => Module.ExecuteAsync(
            Args(("name", "web"), ("namespace", "apps"), ("chart_ref", "$TIMEOPS_INPUT_CHART")),
            ModuleTestArgs.Expand(("TIMEOPS_INPUT_CHART", chart)), shell, false, Ct));

        Assert.Empty(shell.Calls);
    }

    [Theory]
    [InlineData("bitnami/nginx")]
    [InlineData("oci://reg.example/charts/nginx")]
    [InlineData("https://example.com/nginx-1.0.0.tgz")]
    [InlineData("/opt/charts/nginx")]
    [InlineData("./charts/nginx")]
    public async Task ChartRef_OfEachKind_IsAccepted(string chart)
    {
        var shell = new FakeModuleShell().On(HelmModule.Phases.Read, 0, "absent\n");

        var result = await Module.ExecuteAsync(Args(("name", "web"), ("namespace", "apps"), ("chart_ref", chart)), ModuleTestArgs.Expand(),
            shell, checkMode: true, Ct);

        Assert.True(result.Changed);
    }
}
