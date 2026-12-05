using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Application.Features.Docker.Templates;

public enum TemplateInputType
{
    Text,
    Number,
    Select,

    /// <summary>Stored as a workspace secret; the compose file gets its <c>${{ secrets.NAME }}</c> reference.</summary>
    Secret,
}

/// <summary>One form field of a template (spec 2026-12-04-docker-templates-design).</summary>
public sealed record TemplateInput(
    string Name,
    string Label,
    TemplateInputType Type,
    string? Description,
    string? Default,
    bool Required,
    string? Pattern,
    int? Min,
    int? Max,
    IReadOnlyList<string> Options,
    int? Generate);

/// <summary>A built-in Docker application template: its form (inputs, in order) and the compose YAML they fill.</summary>
public sealed record DockerTemplate(string Name, string Title, string Description, int Version, IReadOnlyList<TemplateInput> Inputs,
    string Compose);

/// <summary>A broken template file: the file and path in the message. Built-in templates never throw it (tests).</summary>
public sealed class DockerTemplateException(string message) : Exception(message);

/// <summary>
/// Strict parser of template files: unknown keys, missing fields, wrong types, unknown <c>{{ inputs.X }}</c> references and a
/// compose file that is not YAML are errors.
/// </summary>
public static partial class DockerTemplateParser
{
    public const string ApiVersion = "timeops/v1";
    public const string Kind = "DockerTemplate";
    public const int TextMaxLength = 200;
    /// <summary>A secret input's value stored on the application (UTF-8 bytes).</summary>
    public const int SecretMaxBytes = 4000;
    public const int MaxGenerate = 128;
    public const int MinGenerate = 12;

    private const string ApiVersionKey = "apiVersion";
    private const string KindKey = "kind";
    private const string MetadataKey = "metadata";
    private const string SpecKey = "spec";
    private const string NameKey = "name";
    private const string TitleKey = "title";
    private const string DescriptionKey = "description";
    private const string VersionKey = "version";
    private const string InputsKey = "inputs";
    private const string ComposeKey = "compose";
    private const string LabelKey = "label";
    private const string TypeKey = "type";
    private const string DefaultKey = "default";
    private const string RequiredKey = "required";
    private const string PatternKey = "pattern";
    private const string MinKey = "min";
    private const string MaxKey = "max";
    private const string OptionsKey = "options";
    private const string GenerateKey = "generate";

    private static readonly string[] RootKeys = [ApiVersionKey, KindKey, MetadataKey, SpecKey];
    private static readonly string[] MetadataKeys = [NameKey, TitleKey, DescriptionKey, VersionKey];
    private static readonly string[] SpecKeys = [InputsKey, ComposeKey];
    private static readonly string[] InputKeys = [LabelKey, TypeKey, DescriptionKey, DefaultKey, RequiredKey, PatternKey, MinKey, MaxKey, OptionsKey, GenerateKey];

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    public static partial Regex InputName();

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$")]
    private static partial Regex TemplateName();

    public static DockerTemplate Parse(string yaml, string file)
    {
        YamlMappingNode root;
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            root = stream.Documents.Count == 1 && stream.Documents[0].RootNode is YamlMappingNode mapping
                ? mapping
                : throw Error(file, "", "must be one YAML mapping");
        }
        catch (YamlException error)
        {
            throw Error(file, "", $"is not valid YAML (line {error.Start.Line})");
        }

        Keys(root, RootKeys, file, "");
        if (Text(root, ApiVersionKey, file, "") != ApiVersion) throw Error(file, ApiVersionKey, $"must be {ApiVersion}");
        if (Text(root, KindKey, file, "") != Kind) throw Error(file, KindKey, $"must be {Kind}");
        var metadata = Map(root, MetadataKey, file, "");
        Keys(metadata, MetadataKeys, file, MetadataKey);
        var name = Text(metadata, NameKey, file, MetadataKey);
        if (!TemplateName().IsMatch(name)) throw Error(file, $"{MetadataKey}.{NameKey}", "must be a lowercase DNS label");
        var version = Int(metadata, VersionKey, file, MetadataKey) ?? throw Error(file, $"{MetadataKey}.{VersionKey}", "is required");
        var spec = Map(root, SpecKey, file, "");
        Keys(spec, SpecKeys, file, SpecKey);

        var inputs = new List<TemplateInput>();
        foreach (var (key, node) in Map(spec, InputsKey, file, SpecKey).Children)
        {
            var inputName = ((YamlScalarNode)key).Value ?? "";
            var path = $"{SpecKey}.{InputsKey}.{inputName}";
            if (!InputName().IsMatch(inputName)) throw Error(file, path, "must be lowercase letters, digits and '_'");
            if (node is not YamlMappingNode input) throw Error(file, path, "must be a mapping");
            inputs.Add(ParseInput(inputName, input, file, path));
        }

        var compose = Text(spec, ComposeKey, file, SpecKey);
        var known = inputs.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        try
        {
            foreach (var reference in DockerTemplateRenderer.References(compose))
                if (!known.Contains(reference)) throw Error(file, $"{SpecKey}.{ComposeKey}", $"references unknown input {reference}");
        }
        catch (YamlException error)
        {
            throw Error(file, $"{SpecKey}.{ComposeKey}", $"is not valid YAML (line {error.Start.Line})");
        }

        return new DockerTemplate(name, Text(metadata, TitleKey, file, MetadataKey), Text(metadata, DescriptionKey, file, MetadataKey), version,
            inputs, compose);
    }

    private static TemplateInput ParseInput(string name, YamlMappingNode node, string file, string path)
    {
        Keys(node, InputKeys, file, path);
        var typeText = Text(node, TypeKey, file, path);
        if (!Enum.TryParse<TemplateInputType>(typeText, ignoreCase: true, out var type) || typeText != typeText.ToLowerInvariant())
            throw Error(file, $"{path}.{TypeKey}", "must be text, number, select or secret");
        var options = node.Children.TryGetValue(new YamlScalarNode(OptionsKey), out var optionsNode)
            ? optionsNode is YamlSequenceNode list ? list.Children.Select(o => ((YamlScalarNode)o).Value ?? "").ToList() : throw Error(file, $"{path}.{OptionsKey}", "must be a list")
            : [];
        var input = new TemplateInput(name, Text(node, LabelKey, file, path), type, OptionalText(node, DescriptionKey), OptionalText(node, DefaultKey),
            Bool(node, RequiredKey, file, path) ?? type != TemplateInputType.Secret, OptionalText(node, PatternKey), Int(node, MinKey, file, path),
            Int(node, MaxKey, file, path), options, Int(node, GenerateKey, file, path));

        if (type == TemplateInputType.Select && (options.Count == 0 || input.Default is { } d && !options.Contains(d)))
            throw Error(file, path, "a select needs options, and its default must be one of them");
        if (type != TemplateInputType.Select && options.Count > 0) throw Error(file, $"{path}.{OptionsKey}", "is only for select");
        if (type == TemplateInputType.Secret)
        {
            if (input.Generate is not ({ } g and >= MinGenerate and <= MaxGenerate))
                throw Error(file, $"{path}.{GenerateKey}", $"is required for a secret, {MinGenerate}–{MaxGenerate}");
            if (input.Default is not null) throw Error(file, $"{path}.{DefaultKey}", "a secret has no default (it is generated)");
        }
        else if (input.Generate is not null)
        {
            throw Error(file, $"{path}.{GenerateKey}", "is only for secret");
        }
        if (input.Pattern is { } pattern)
        {
            try
            {
                _ = new Regex(pattern);
            }
            catch (ArgumentException)
            {
                throw Error(file, $"{path}.{PatternKey}", "is not a valid regular expression");
            }
        }
        var problem = input.Default is { } value ? DockerTemplateRenderer.Problem(input, value) : null;
        if (problem is not null) throw Error(file, $"{path}.{DefaultKey}", problem);
        return input;
    }

    private static void Keys(YamlMappingNode node, string[] allowed, string file, string path)
    {
        foreach (var key in node.Children.Keys)
        {
            var text = ((YamlScalarNode)key).Value ?? "";
            if (!allowed.Contains(text)) throw Error(file, path.Length == 0 ? text : $"{path}.{text}", "is not a known key");
        }
    }

    private static YamlMappingNode Map(YamlMappingNode node, string key, string file, string path) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var child) && child is YamlMappingNode map
            ? map
            : throw Error(file, Join(path, key), "is required (a mapping)");

    private static string Text(YamlMappingNode node, string key, string file, string path) =>
        OptionalText(node, key) is { Length: > 0 } text ? text : throw Error(file, Join(path, key), "is required");

    private static string? OptionalText(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var child) ? (child as YamlScalarNode)?.Value : null;

    private static int? Int(YamlMappingNode node, string key, string file, string path) =>
        OptionalText(node, key) is not { } text ? null
        : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value
        : throw Error(file, Join(path, key), "must be a whole number");

    private static bool? Bool(YamlMappingNode node, string key, string file, string path) =>
        OptionalText(node, key) switch
        {
            null => null,
            "true" => true,
            "false" => false,
            _ => throw Error(file, Join(path, key), "must be true or false"),
        };

    private static string Join(string path, string key) => path.Length == 0 ? key : $"{path}.{key}";

    private static DockerTemplateException Error(string file, string path, string message) =>
        new(path.Length == 0 ? $"{file}: {message}" : $"{file}: {path} {message}");
}

/// <summary>The built-in templates (embedded <c>DockerTemplates/*.yaml</c>), parsed once; a broken one throws at load.</summary>
public sealed class DockerTemplateCatalog
{
    private const string ResourcePrefix = "DockerTemplates/";

    private static readonly Lazy<DockerTemplateCatalog> BuiltInCatalog = new(LoadBuiltIns);

    private readonly IReadOnlyDictionary<string, DockerTemplate> _templates;

    public DockerTemplateCatalog(IEnumerable<DockerTemplate> templates) =>
        _templates = templates.ToDictionary(t => t.Name, StringComparer.Ordinal);

    public static DockerTemplateCatalog BuiltIn => BuiltInCatalog.Value;

    public IReadOnlyList<DockerTemplate> All => [.. _templates.Values.OrderBy(t => t.Title, StringComparer.Ordinal)];

    public DockerTemplate? Find(string name) => _templates.GetValueOrDefault(name);

    private static DockerTemplateCatalog LoadBuiltIns()
    {
        var assembly = typeof(DockerTemplateCatalog).Assembly;
        var templates = new List<DockerTemplate>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            templates.Add(DockerTemplateParser.Parse(reader.ReadToEnd(), resource));
        }
        return new DockerTemplateCatalog(templates);
    }
}
