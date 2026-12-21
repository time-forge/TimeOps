using TimeOps.Application.Features.Pipelines;
using Xunit;

namespace TimeOps.UnitTests.Features.Pipelines;

/// <summary>The pipeline file (docs/superpowers/specs/2026-12-20-pipelines-design.md "The file").</summary>
public sealed class PipelineParserTests
{
    private const string Full = """
        apiVersion: timeops/v1
        kind: Pipeline
        metadata:
          name: shop
        spec:
          dockerHost: server-1
          tag: 1.4.${{ run.number }}
          sources:
            api: { repository: shop-api, branch: main }
            fe: { repository: shop-fe }
          steps:
            - name: Build api
              type: build
              source: api
              with: { context: src, dockerfile: docker/Api.Dockerfile, image: shop/api }
            - name: Build fe
              type: build
              source: fe
              with: { image: shop/fe }
        """;

    private const string Minimal = """
        apiVersion: timeops/v1
        kind: Pipeline
        metadata:
          name: shop
        spec:
          dockerHost: server-1
          sources:
            app: { repository: shop }
          steps:
            - name: Build
              type: build
              with: { image: shop/api }
        """;

    private static PipelineFormatException Refused(string yaml) => Assert.Throws<PipelineFormatException>(() => PipelineParser.Parse(yaml));

    [Fact]
    public void Parse_FullFile_ReadsEveryValue()
    {
        var pipeline = PipelineParser.Parse(Full);

        Assert.Equal("shop", pipeline.Name);
        Assert.Equal("server-1", pipeline.DockerHost);
        Assert.Equal("1.4.12", pipeline.TagFor(12));
        Assert.Equal([new PipelineSource("api", "shop-api", "main"), new PipelineSource("fe", "shop-fe", null)], pipeline.Sources);
        Assert.Equal(
            [
                new PipelineBuildStep("Build api", "api", "src", "docker/Api.Dockerfile", "shop/api"),
                new PipelineBuildStep("Build fe", "fe", ".", "Dockerfile", "shop/fe"),
            ],
            pipeline.Steps);
    }

    private const string Deploy = """
        apiVersion: timeops/v1
        kind: Pipeline
        metadata:
          name: shop
        spec:
          dockerHost: server-1
          tag: 2.5.0
          steps:
            - name: Deploy
              type: deploy
              with:
                variable: { group: staging, name: SHOP_TAG }
                apps: [api, fe]
        """;

    /// <summary>Nothing is built: no sources, and a fixed tag overwrites no image.</summary>
    [Fact]
    public void Parse_DeployOnly_NeedsNoSources_AndMayHaveAFixedTag()
    {
        var pipeline = PipelineParser.Parse(Deploy);

        Assert.Empty(pipeline.Sources);
        Assert.Equal("2.5.0", pipeline.TagFor(3));
        var step = Assert.IsType<PipelineDeployStep>(Assert.Single(pipeline.Steps));
        Assert.Equal(new PipelineVariable("staging", "SHOP_TAG"), step.Variable);
        Assert.Equal(["api", "fe"], step.Apps);
    }

    [Fact]
    public void Parse_DeployWithoutAVariable_OnlyAppliesAgain()
    {
        var pipeline = PipelineParser.Parse(Deploy.Replace("        variable: { group: staging, name: SHOP_TAG }\n", "", StringComparison.Ordinal)
            .Replace("  tag: 2.5.0\n", "", StringComparison.Ordinal));

        Assert.Null(Assert.IsType<PipelineDeployStep>(Assert.Single(pipeline.Steps)).Variable);
    }

    [Theory]
    [InlineData("apps: [api, fe]", "apps: []", "spec.steps[0].with.apps needs at least one application", 13)]
    [InlineData("apps: [api, fe]", "apps: [api, api]", "spec.steps[0].with.apps[1] 'api' is named twice", 13)]
    [InlineData("apps: [api, fe]", "apps: [api, '']", "spec.steps[0].with.apps[1] is required", 13)]
    [InlineData("apps: [api, fe]", "apps: [api]\n        image: shop/api", "spec.steps[0].with.image is not a setting of a deploy step", 14)]
    [InlineData("type: deploy", "type: deploy\n      source: app", "spec.steps[0].source is not a setting of a deploy step", 11)]
    [InlineData("name: SHOP_TAG", "name: shop-tag", "spec.steps[0].with.variable.name", 12)]
    [InlineData("group: staging, ", "", "spec.steps[0].with.variable.group is required", 12)]
    [InlineData("tag: 2.5.0", "tag: 'a b'", "spec.tag", 7)]
    [InlineData("  tag: 2.5.0\n", "", "spec.tag is required", 6)]
    public void Parse_WrongDeployStep_NamesTheProblemAndTheLine(string valid, string wrong, string message, int line)
    {
        Assert.Contains(valid, Deploy, StringComparison.Ordinal);

        var error = Refused(Deploy.Replace(valid, wrong, StringComparison.Ordinal));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        Assert.Equal(line, error.Line);
    }

    [Fact]
    public void Parse_TooManyApplications_IsRefused() =>
        Assert.Contains($"at most {PipelineParser.MaxApps}", Refused(Deploy.Replace("[api, fe]",
            $"[{string.Join(", ", Enumerable.Range(0, PipelineParser.MaxApps + 1).Select(i => $"a{i}"))}]", StringComparison.Ordinal)).Message,
            StringComparison.Ordinal);

    /// <summary>One build step is enough: then sources and a new tag per run are required again.</summary>
    [Fact]
    public void Parse_BuildAndDeploy_KeepsTheRulesOfABuild()
    {
        var both = Deploy + "\n    - { name: Build, type: build, with: { image: shop/api } }";

        Assert.Contains("must contain ${{ run.number }}", Refused(both).Message, StringComparison.Ordinal);
        Assert.Contains("spec.sources needs at least one source",
            Refused(both.Replace("2.5.0", "${{ run.number }}", StringComparison.Ordinal)).Message, StringComparison.Ordinal);
        var error = Refused(Minimal.Replace("image: shop/api", "image: shop/api, apps: [api]", StringComparison.Ordinal));
        Assert.Contains("with.apps is not a setting of a build step", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_OneSourceAndNoTag_UsesTheSourceAndTheRunNumber()
    {
        var pipeline = PipelineParser.Parse(Minimal);

        Assert.Equal("app", Assert.IsType<PipelineBuildStep>(Assert.Single(pipeline.Steps)).Source);
        Assert.Equal("7", pipeline.TagFor(7));
    }

    [Theory]
    [InlineData("kind: Pipeline", "kind: Profile", "kind must be 'Pipeline'", 2)]
    [InlineData("apiVersion: timeops/v1", "apiVersion: v2", "apiVersion must be 'timeops/v1'", 1)]
    [InlineData("type: build", "type: shell", "'shell' is not a step type (build, deploy)", 11)]
    [InlineData("dockerHost: server-1", "dockerHost: ''", "spec.dockerHost is required", 6)]
    [InlineData("image: shop/api", "image: Shop/API", "lower-case image name", 12)]
    [InlineData("image: shop/api", "image: shop/api, context: ../other", "relative to the source", 12)]
    [InlineData("image: shop/api", "context: src", "spec.steps[0].with.image is required", 12)]
    [InlineData("repository: shop", "repository: shop, branch: 'a b'", "branch", 8)]
    [InlineData("name: Build", "name: \"Build\\u202E\"", "spec.steps[0].name", 10)]
    public void Parse_WrongValue_NamesTheProblemAndTheLine(string valid, string wrong, string message, int line)
    {
        Assert.Contains(valid, Minimal, StringComparison.Ordinal);

        var error = Refused(Minimal.Replace(valid, wrong, StringComparison.Ordinal));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        Assert.Equal(line, error.Line);
    }

    [Theory]
    [InlineData("  triggers: []\n")]
    [InlineData("  stages: []\n")]
    public void Parse_UnknownKey_IsRefused(string extra) => Assert.NotNull(Refused(Minimal + "\n" + extra).Line);

    /// <summary>A fixed tag would be written again by the next run, so going back to an older run would start another image.</summary>
    [Theory]
    [InlineData("1.4", "must contain ${{ run.number }}")]
    [InlineData("${{ run.number }}-${{ vars.X }}", "only ${{ run.number }}")]
    [InlineData("a b ${{ run.number }}", "spec.tag")]
    public void Parse_Tag_MustBeNewOnEveryRun(string tag, string message)
    {
        var error = Refused(Minimal.Replace("  dockerHost: server-1", $"  dockerHost: server-1\n  tag: '{tag}'", StringComparison.Ordinal));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_SeveralSources_AStepMustPickOne()
    {
        var error = Refused(Full.Replace("      source: fe\n", "", StringComparison.Ordinal));
        Assert.Contains("spec.steps[1].source", error.Message, StringComparison.Ordinal);

        error = Refused(Full.Replace("source: fe", "source: web", StringComparison.Ordinal));
        Assert.Contains("'web' is not one of spec.sources", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_TheSameStepNameOrImageTwice_IsRefused()
    {
        Assert.Contains("used twice", Refused(Full.Replace("Build fe", "Build api", StringComparison.Ordinal)).Message, StringComparison.Ordinal);
        Assert.Contains("built twice", Refused(Full.Replace("shop/fe", "shop/api", StringComparison.Ordinal)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_OverTheLimits_IsRefused()
    {
        var steps = string.Concat(Enumerable.Range(0, PipelineParser.MaxSteps + 1)
            .Select(i => $"\n    - {{ name: s{i}, type: build, with: {{ image: shop/i{i} }} }}"));
        var head = Minimal[..Minimal.IndexOf("    - name", StringComparison.Ordinal)].TrimEnd('\n');
        Assert.Contains($"at most {PipelineParser.MaxSteps}", Refused(head + steps).Message, StringComparison.Ordinal);

        Assert.Contains("longer than", Refused(Minimal + "\n# " + new string('x', PipelineParser.MaxBytes)).Message, StringComparison.Ordinal);
    }

    /// <summary>Every one of these is a 400 in the form, never a crash or a 500 (docs/security.md SEC-57, SEC-104).</summary>
    [Theory]
    [InlineData("")]
    [InlineData("just text")]
    [InlineData("a: [1, 2\nb: 3")]
    [InlineData("? [a]\n: b")]
    [InlineData("a: &x [*x]")]
    [InlineData("kind: Pipeline\nkind: Pipeline")]
    [InlineData("spec: { steps: [null] }")]
    [InlineData("spec: { sources: { a: null } }")]
    public void Parse_HostileOrBrokenYaml_IsAFormatError(string yaml) => Refused(yaml);

    [Fact]
    public void Parse_NullEntriesInAValidFile_AreFormatErrors()
    {
        Refused(Minimal + "\n    -\n");
        Refused(Minimal.Replace("{ repository: shop }", "", StringComparison.Ordinal));
        Refused(Minimal.Replace("with: { image: shop/api }", "with:", StringComparison.Ordinal));
        Refused(Minimal + "\n---\n" + Minimal);
        Refused(string.Concat(Enumerable.Repeat("[", 5000)));
    }
}
