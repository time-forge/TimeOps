using TimeOps.Application.Features.Docker;
using YamlDotNet.RepresentationModel;
using Xunit;

namespace TimeOps.UnitTests.Features.Docker;

/// <summary>The label that makes compose recreate a service whose inline config content holds a changed value.</summary>
public sealed class DockerConfigRolloutTests
{
    private const string Compose = """
        services:
          web:
            image: nginx
            configs:
              - source: app
                target: /etc/app.conf
          short:
            image: nginx
            configs: [app]
          api:
            image: nginx
            environment:
              API_URL: ${TIMEOPS_VAR_API_URL}
          other:
            image: nginx
            configs: [plain]
        configs:
          app:
            content: "api=${TIMEOPS_VAR_API_URL} key=${TIMEOPS_SECRET_KEY}"
          plain:
            content: "x=1"
        """;

    private static Dictionary<string, string> Stamps(string url = "https://a", string key = "id:1") =>
        new() { ["TIMEOPS_VAR_API_URL"] = url, ["TIMEOPS_SECRET_KEY"] = key, ["TIMEOPS_VAR_UNUSED"] = "u" };

    private static YamlMappingNode Service(string compose, string name)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(compose));
        return (YamlMappingNode)stream.Documents[0].RootNode["services"][name];
    }

    private static string? Label(string compose, string service) =>
        Service(compose, service).Children.TryGetValue("labels", out var labels)
        && ((YamlMappingNode)labels).Children.TryGetValue(DockerConfigRollout.Label, out var value) ? value.ToString() : null;

    [Fact]
    public void Stamp_OnlyServicesWhoseConfigHoldsAValue()
    {
        var stamped = DockerConfigRollout.Stamp(Compose, Stamps());

        Assert.NotNull(Label(stamped, "web"));
        Assert.Equal(Label(stamped, "web"), Label(stamped, "short"));
        Assert.Null(Label(stamped, "api"));
        Assert.Null(Label(stamped, "other"));
    }

    [Fact]
    public void Stamp_ChangesWithAUsedValueOrVersion_AndOnlyThen()
    {
        var before = Label(DockerConfigRollout.Stamp(Compose, Stamps()), "web");

        Assert.Equal(before, Label(DockerConfigRollout.Stamp(Compose, Stamps()), "web"));
        Assert.Equal(before, Label(DockerConfigRollout.Stamp(Compose, new Dictionary<string, string>(Stamps()) { ["TIMEOPS_VAR_UNUSED"] = "v" }), "web"));
        Assert.NotEqual(before, Label(DockerConfigRollout.Stamp(Compose, Stamps(url: "https://b")), "web"));
        Assert.NotEqual(before, Label(DockerConfigRollout.Stamp(Compose, Stamps(key: "id:2")), "web"));
    }

    [Fact]
    public void Stamp_WithoutAConfigHoldingAValue_ReturnsTheFileAsWritten()
    {
        const string compose = "services:\n  web:\n    image: nginx # kept\n    environment: { A: \"${TIMEOPS_VAR_API_URL}\" }\n";

        Assert.Same(compose, DockerConfigRollout.Stamp(compose, Stamps()));
    }

    [Theory]
    [InlineData("labels: { own: \"1\" }")]
    [InlineData("labels: [\"own=1\"]")]
    public void Stamp_KeepsTheUsersLabels(string labels)
    {
        var stamped = DockerConfigRollout.Stamp(Compose.Replace("    image: nginx\n    configs: [app]", $"    image: nginx\n    {labels}\n    configs: [app]"),
            Stamps());

        var node = Service(stamped, "short")["labels"];
        var all = node is YamlMappingNode map
            ? map.Children.Select(c => $"{c.Key}={c.Value}").ToList()
            : ((YamlSequenceNode)node).Children.Select(c => c.ToString()).ToList();
        Assert.Contains("own=1", all);
        Assert.Contains(all, l => l.StartsWith(DockerConfigRollout.Label + "=", StringComparison.Ordinal));
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void Stamp_SharedYaml_ReadsMergedKeys_AndLeavesOtherServicesAlone()
    {
        const string compose = """
            x-base: &base
              labels: &labels { own: "1" }
              configs: [app]
            services:
              web:
                <<: *base
                image: nginx
              db:
                image: postgres
                labels: *labels
            configs:
              app:
                content: "${TIMEOPS_VAR_API_URL}"
            """;

        var stamped = DockerConfigRollout.Stamp(compose, Stamps());

        Assert.NotNull(Label(stamped, "web"));
        Assert.Equal("1", Service(stamped, "web")["labels"]["own"].ToString());
        Assert.Null(Label(stamped, "db"));
    }

    [Fact]
    public void Stamp_OddShapes_AreLeftToCompose()
    {
        const string compose = """
            services:
              web:
                image: nginx
                configs: { app: x }
              none:
            configs:
              app:
                content: "${TIMEOPS_VAR_API_URL}"
              empty:
            """;

        Assert.Same(compose, DockerConfigRollout.Stamp(compose, Stamps()));
    }
}
