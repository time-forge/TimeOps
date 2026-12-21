using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Builds.Validators;
using TimeOps.Contracts.Builds;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using BuildRun = TimeOps.Domains.Entities.BuildRun;

namespace TimeOps.Application.Features.Pipelines;

/// <summary>
/// Strict parsing of a pipeline file: unknown keys, wrong types and values a build would refuse are errors with a line.
/// Build values go through the rules of the Builds form (<see cref="StartBuildRequestValidator"/>), so both accept the same.
/// </summary>
public static partial class PipelineParser
{
    public const string ApiVersion = "timeops/v1";
    public const string Kind = "Pipeline";
    public const int MaxBytes = 64_000;
    public const int MaxSources = 10;
    public const int MaxSteps = 30;
    public const int MaxApps = 20;
    public const int MaxNameLength = 100;

    private const string ExpressionStart = "${{";
    private const string SpecPath = "spec";

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,62}\z")]
    private static partial Regex SourceName();

    private static readonly StartBuildRequestValidator BuildRules = new();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .WithMaximumRecursion(YamlLimits.MaxDepth)
        .Build();

    public static PipelineDefinition Parse(string yaml)
    {
        if (Encoding.UTF8.GetByteCount(yaml) > MaxBytes) throw new PipelineFormatException($"The YAML is longer than {MaxBytes} bytes.", null);
        var (doc, root) = Read(yaml);
        return new Reader(root).Pipeline(doc);
    }

    /// <summary>The tree first: it applies the depth and alias limits (SEC-57) and knows the line of every value.</summary>
    private static (PipelineDoc Doc, YamlNode Root) Read(string yaml)
    {
        try
        {
            var stream = YamlLimits.Load(yaml);
            if (stream.Documents.Count != 1) throw new PipelineFormatException("The file must hold exactly one YAML document.", null);
            var doc = Deserializer.Deserialize<PipelineDoc?>(yaml) ?? throw new PipelineFormatException("The file is empty.", null);
            return (doc, stream.Documents[0].RootNode);
        }
        catch (YamlException error)
        {
            throw new PipelineFormatException($"Line {error.Start.Line}, column {error.Start.Column}: {Innermost(error).Message}", (int)error.Start.Line, error);
        }
        // YamlDotNet throws these for some malformed input instead of a YamlException (docs/security.md SEC-104).
        catch (Exception error) when (error is InvalidOperationException or InvalidCastException or ArgumentException)
        {
            throw new PipelineFormatException("The file is not valid YAML.", null, error);
        }
    }

    private static Exception Innermost(Exception error) => error.InnerException is { } inner ? Innermost(inner) : error;

    /// <summary>Checks the values; <paramref name="root"/> gives an error its line.</summary>
    private sealed class Reader(YamlNode root)
    {
        public PipelineDefinition Pipeline(PipelineDoc doc)
        {
            if (doc.ApiVersion != ApiVersion) throw Error($"must be '{ApiVersion}'", "apiVersion");
            if (doc.Kind != Kind) throw Error($"must be '{Kind}'", "kind");
            var name = Name(doc.Metadata?.Name, "metadata", "name");
            var spec = doc.Spec ?? throw Error("is required", SpecPath);
            var host = Required(spec.DockerHost, SpecPath, "dockerHost");
            // Only a file of nothing but deploy steps builds nothing; any other is held to the rules of a build.
            var builds = spec.Steps is null || spec.Steps.Any(s => s?.Type != PipelineStepTypes.Deploy);
            var tag = Tag(spec, builds);
            var sources = Sources(spec.Sources, builds);
            return new PipelineDefinition(name, host, tag, sources, Steps(spec.Steps, sources, tag));
        }

        private string Tag(SpecDoc spec, bool builds)
        {
            var value = spec.Tag;
            if (value is null && !builds && spec.Steps!.Any(s => s?.With?.Variable is not null))
                throw Error("is required: no step builds an image, so the variable needs the version to set", SpecPath, "tag");
            if (value is null) return PipelineDefinition.RunNumber;
            var rest = PipelineDefinition.RunNumberExpression().Replace(value, string.Empty);
            if (rest.Contains(ExpressionStart, StringComparison.Ordinal))
                throw Error($"may use only {PipelineDefinition.RunNumber}", SpecPath, "tag");
            if (builds && rest.Length == value.Length)
                throw Error($"must contain {PipelineDefinition.RunNumber}: a tag is never used twice", SpecPath, "tag");
            CheckBuild(Build(tag: LongestTag(value)), _ => [SpecPath, "tag"]);
            return value;
        }

        private List<PipelineSource> Sources(Dictionary<string, SourceDoc?>? docs, bool builds)
        {
            if (docs is null || docs.Count == 0) return builds ? throw Error("needs at least one source", SpecPath, "sources") : [];
            if (docs.Count > MaxSources) throw Error($"may hold at most {MaxSources} sources", SpecPath, "sources");
            var sources = new List<PipelineSource>();
            foreach (var (name, doc) in docs)
            {
                if (!SourceName().IsMatch(name))
                    throw Error("has a name that is not lower-case letters, digits, '-' and '_' (at most 63)", SpecPath, "sources", name);
                var repository = Required(doc?.Repository, SpecPath, "sources", name, "repository");
                CheckBuild(Build(revision: doc!.Branch), _ => [SpecPath, "sources", name, "branch"]);
                sources.Add(new PipelineSource(name, repository, string.IsNullOrEmpty(doc.Branch) ? null : doc.Branch));
            }
            return sources;
        }

        private List<PipelineStep> Steps(List<StepDoc?>? docs, List<PipelineSource> sources, string tag)
        {
            if (docs is null || docs.Count == 0) throw Error("needs at least one step", SpecPath, "steps");
            if (docs.Count > MaxSteps) throw Error($"may hold at most {MaxSteps} steps", SpecPath, "steps");
            var steps = new List<PipelineStep>();
            for (var i = 0; i < docs.Count; i++)
            {
                var doc = docs[i] ?? throw Error("is empty", SpecPath, "steps", i);
                var step = Step(doc, i, sources, tag);
                if (steps.Any(s => s.Name == step.Name)) throw Error($"'{step.Name}' is used twice", SpecPath, "steps", i, "name");
                if (step is PipelineBuildStep build && steps.OfType<PipelineBuildStep>().Any(s => s.Image == build.Image))
                    throw Error($"'{build.Image}' is built twice", SpecPath, "steps", i, "with", "image");
                steps.Add(step);
            }
            return steps;
        }

        private PipelineStep Step(StepDoc doc, int i, List<PipelineSource> sources, string tag)
        {
            var name = Name(doc.Name, SpecPath, "steps", i, "name");
            return Required(doc.Type, SpecPath, "steps", i, "type") switch
            {
                PipelineStepTypes.Build => BuildStep(name, doc, i, sources, tag),
                PipelineStepTypes.Deploy => DeployStep(name, doc, i),
                var other => throw Error($"'{other}' is not a step type ({PipelineStepTypes.Build}, {PipelineStepTypes.Deploy})", SpecPath, "steps", i, "type"),
            };
        }

        private PipelineDeployStep DeployStep(string name, StepDoc doc, int i)
        {
            const string foreign = "is not a setting of a deploy step";
            if (doc.Source is not null) throw Error(foreign, SpecPath, "steps", i, "source");
            if (doc.With?.Image is not null) throw Error(foreign, SpecPath, "steps", i, "with", "image");
            if (doc.With?.Context is not null) throw Error(foreign, SpecPath, "steps", i, "with", "context");
            if (doc.With?.Dockerfile is not null) throw Error(foreign, SpecPath, "steps", i, "with", "dockerfile");
            PipelineVariable? variable = null;
            if (doc.With?.Variable is { } target)
            {
                var group = Required(target.Group, SpecPath, "steps", i, "with", "variable", "group");
                var key = Required(target.Name, SpecPath, "steps", i, "with", "variable", "name");
                if (SecretNames.Normalize(key) != key)
                    throw Error("must be a variable name: upper-case letters, digits and '_', starting with a letter", SpecPath, "steps", i, "with",
                        "variable", "name");
                variable = new PipelineVariable(group, key);
            }
            var docs = doc.With?.Apps;
            if (docs is null || docs.Count == 0) throw Error("needs at least one application", SpecPath, "steps", i, "with", "apps");
            if (docs.Count > MaxApps) throw Error($"may hold at most {MaxApps} applications", SpecPath, "steps", i, "with", "apps");
            var apps = new List<string>();
            for (var n = 0; n < docs.Count; n++)
            {
                var app = Required(docs[n], SpecPath, "steps", i, "with", "apps", n);
                if (apps.Contains(app)) throw Error($"'{app}' is named twice", SpecPath, "steps", i, "with", "apps", n);
                apps.Add(app);
            }
            return new PipelineDeployStep(name, variable, apps);
        }

        private PipelineBuildStep BuildStep(string name, StepDoc doc, int i, List<PipelineSource> sources, string tag)
        {
            if (doc.Source is null && sources.Count > 1) throw Error("is required: the pipeline has several sources", SpecPath, "steps", i, "source");
            var source = doc.Source ?? sources[0].Name;
            if (sources.All(s => s.Name != source)) throw Error($"'{source}' is not one of spec.sources", SpecPath, "steps", i, "source");
            if (doc.With?.Variable is not null) throw Error("is not a setting of a build step", SpecPath, "steps", i, "with", "variable");
            if (doc.With?.Apps is not null) throw Error("is not a setting of a build step", SpecPath, "steps", i, "with", "apps");
            var image = Required(doc.With?.Image, SpecPath, "steps", i, "with", "image");
            var context = doc.With!.Context ?? BuildRun.RootContext;
            var dockerfile = doc.With.Dockerfile ?? BuildRun.DefaultDockerfile;
            CheckBuild(Build(context: context, dockerfile: dockerfile, image: image, tag: LongestTag(tag)), property => property switch
            {
                nameof(StartBuildRequest.ImageTag) => [SpecPath, "tag"],
                nameof(StartBuildRequest.ContextPath) => [SpecPath, "steps", i, "with", "context"],
                nameof(StartBuildRequest.DockerfilePath) => [SpecPath, "steps", i, "with", "dockerfile"],
                _ => [SpecPath, "steps", i, "with", "image"],
            });
            return new PipelineBuildStep(name, source, context, dockerfile, image);
        }

        private static string LongestTag(string tag) =>
            PipelineDefinition.RunNumberExpression().Replace(tag, int.MaxValue.ToString(CultureInfo.InvariantCulture));

        private static StartBuildRequest Build(string? revision = null, string? context = null, string? dockerfile = null, string? image = null,
            string? tag = null) =>
            new(BuildSourceKind.Repository, Guid.AllBitsSet, Guid.AllBitsSet, revision, DockerfilePath: dockerfile, ContextPath: context,
                ImageName: image, ImageTag: tag);

        private void CheckBuild(StartBuildRequest request, Func<string, object[]> path)
        {
            if (BuildRules.Validate(request).Errors is [var first, ..]) throw Error(first.ErrorMessage, path(first.PropertyName));
        }

        private string Required(string? value, params object[] path)
        {
            if (string.IsNullOrWhiteSpace(value)) throw Error("is required", path);
            if (value.Length > BuildRun.NameMaxLength) throw Error($"must be at most {BuildRun.NameMaxLength} characters", path);
            return value;
        }

        private string Name(string? value, params object[] path)
        {
            var name = Required(value, path);
            if (name.Length > MaxNameLength) throw Error($"must be at most {MaxNameLength} characters", path);
            return DisplayTextValidationExtensions.IsSafeName(name) ? name : throw Error(DisplayTextValidationExtensions.NameMessage, path);
        }

        /// <param name="path">Keys (string) and list positions (int) from the root.</param>
        private PipelineFormatException Error(string message, params object[] path)
        {
            var text = new StringBuilder();
            foreach (var part in path)
            {
                if (part is int index) text.Append(CultureInfo.InvariantCulture, $"[{index}]");
                else text.Append(text.Length > 0 ? "." : string.Empty).Append(part);
            }
            return new PipelineFormatException($"{text} {message}", Line(path));
        }

        /// <summary>The line of the value, or of the closest parent that is in the file.</summary>
        private int? Line(object[] path)
        {
            var node = root;
            foreach (var part in path)
            {
                var next = (node, part) switch
                {
                    (YamlMappingNode map, string key) => map.Children.FirstOrDefault(c => c.Key is YamlScalarNode k && k.Value == key).Value,
                    (YamlSequenceNode list, int index) when index < list.Children.Count => list.Children[index],
                    _ => null,
                };
                if (next is null) break;
                node = next;
            }
            return (int)node.Start.Line;
        }
    }

    // YAML shape. Unknown keys make YamlDotNet throw (no IgnoreUnmatchedProperties).
    private sealed class PipelineDoc
    {
        public string? ApiVersion { get; set; }
        public string? Kind { get; set; }
        public MetadataDoc? Metadata { get; set; }
        public SpecDoc? Spec { get; set; }
    }

    private sealed class MetadataDoc
    {
        public string? Name { get; set; }
    }

    private sealed class SpecDoc
    {
        public string? DockerHost { get; set; }
        public string? Tag { get; set; }
        public Dictionary<string, SourceDoc?>? Sources { get; set; }
        public List<StepDoc?>? Steps { get; set; }
    }

    private sealed class SourceDoc
    {
        public string? Repository { get; set; }
        public string? Branch { get; set; }
    }

    private sealed class StepDoc
    {
        public string? Name { get; set; }
        public string? Type { get; set; }
        public string? Source { get; set; }
        public WithDoc? With { get; set; }
    }

    /// <summary>The settings of every step type; each type refuses the others' keys.</summary>
    private sealed class WithDoc
    {
        public string? Context { get; set; }
        public string? Dockerfile { get; set; }
        public string? Image { get; set; }
        public VariableDoc? Variable { get; set; }
        public List<string?>? Apps { get; set; }
    }

    private sealed class VariableDoc
    {
        public string? Group { get; set; }
        public string? Name { get; set; }
    }
}
