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

    [Fact]
    public void Parse_OneSourceAndNoTag_UsesTheSourceAndTheRunNumber()
    {
        var pipeline = PipelineParser.Parse(Minimal);

        Assert.Equal("app", Assert.Single(pipeline.Steps).Source);
        Assert.Equal("7", pipeline.TagFor(7));
    }

    [Theory]
    [InlineData("kind: Pipeline", "kind: Profile", "kind must be 'Pipeline'", 2)]
    [InlineData("apiVersion: timeops/v1", "apiVersion: v2", "apiVersion must be 'timeops/v1'", 1)]
    [InlineData("type: build", "type: shell", "'shell' is not a step type", 11)]
    [InlineData("type: build", "type: deploy", "deploy steps are not available yet", 11)]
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
