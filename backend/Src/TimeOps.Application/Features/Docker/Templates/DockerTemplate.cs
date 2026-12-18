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

    /// <summary>Stored encrypted on the application, or a <c>${{ secrets.NAME }}</c> reference; never written into the compose file.</summary>
    Secret,
}

/// <summary>
/// One form field of a template (spec 2026-12-04-docker-templates-design). <see cref="Options"/>: a select's only values,
/// or a text's suggestions (any value matching <see cref="Pattern"/> is accepted, e.g. an image tag).
/// </summary>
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

/// <summary>
/// How a client reaches the application's main service: <see cref="Service"/> (a compose service) on <see cref="Port"/>
/// inside the project network. <see cref="User"/> and <see cref="Database"/> name text inputs, <see cref="Password"/> a
/// secret input (never a value). <see cref="Url"/> is a pattern with <c>{user}</c>, <c>{password}</c>, <c>{host}</c>,
/// <c>{port}</c> and <c>{database}</c>, filled by the client.
/// </summary>
public sealed record TemplateConnection(string Scheme, string Service, int Port, string? User, string? Database, string? Password, string Url);

/// <summary>
/// The application's web interface: <see cref="Service"/> (a compose service) serving HTTP on <see cref="Port"/> inside the
/// project network. A new domain points there by default.
/// </summary>
public sealed record TemplateWeb(string Service, int Port);

/// <summary>
/// A built-in Docker application template: its form (inputs, in order) and the compose YAML they fill. <see cref="Category"/>
/// and <see cref="Icon"/> are hints for the template picker.
/// </summary>
public sealed record DockerTemplate(string Name, string Title, string Description, int Version, string? Category, string? Icon,
    IReadOnlyList<TemplateInput> Inputs, string Compose, TemplateConnection? Connection, TemplateWeb? Web = null)
{
    /// <summary>
    /// The service that joins the host's shared network under the application's name: the connection's (a database other
    /// apps reach), else the web interface's (a tool that reaches the databases, e.g. a database admin UI); null = none.
    /// </summary>
    public string? SharedNetworkService => Connection?.Service ?? Web?.Service;
}

/// <summary>
/// The template categories (<c>metadata.category</c>), by what the application is for; a template file naming another one
/// is refused, so a typo never adds a filter to the picker. Add a category here (and to docs/api/docker.md).
/// </summary>
public static class TemplateCategories
{
    public const string Database = "database";
    public const string Application = "application";

    /// <summary>Created by TimeOps only (the proxy): hidden from the template picker.</summary>
    public const string System = "system";

    public static readonly IReadOnlyList<string> All = [Database, Application, System];
}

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
    private const string CategoryKey = "category";
    private const string IconKey = "icon";
    private const string ConnectionKey = "connection";
    private const string SchemeKey = "scheme";
    private const string ServiceKey = "service";
    private const string PortKey = "port";
    private const string UserKey = "user";
    private const string DatabaseKey = "database";
    private const string PasswordKey = "password";
    private const string UrlKey = "url";
    private const string WebKey = "web";
    private const string ServicesKey = DockerTemplateRenderer.ServicesKey;
    private const int MaxPort = 65535;

    /// <summary>The placeholders a connection URL may use.</summary>
    public static readonly IReadOnlyList<string> UrlPlaceholders = ["user", "password", "host", "port", "database"];

    private static readonly string[] RootKeys = [ApiVersionKey, KindKey, MetadataKey, SpecKey];
    private static readonly string[] MetadataKeys = [NameKey, TitleKey, DescriptionKey, VersionKey, CategoryKey, IconKey];
    private static readonly string[] SpecKeys = [InputsKey, ComposeKey, ConnectionKey, WebKey];
    private static readonly string[] WebKeys = [ServiceKey, PortKey];
    private static readonly string[] ConnectionKeys = [SchemeKey, ServiceKey, PortKey, UserKey, DatabaseKey, PasswordKey, UrlKey];
    private static readonly string[] InputKeys = [LabelKey, TypeKey, DescriptionKey, DefaultKey, RequiredKey, PatternKey, MinKey, MaxKey, OptionsKey, GenerateKey];

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    public static partial Regex InputName();

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$")]
    private static partial Regex TemplateName();

    [GeneratedRegex("^[a-z][a-z0-9+.-]*$")]
    private static partial Regex Scheme();

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex UrlPlaceholder();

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
        // Resource limits come from the application only (DockerTemplateRenderer writes them), never from the template too.
        if (ServicesDeclaringResources(compose).FirstOrDefault() is { } limited)
            throw Error(file, $"{SpecKey}.{ComposeKey}.{ServicesKey}.{limited}.{DockerTemplateRenderer.DeployKey}.{DockerTemplateRenderer.ResourcesKey}",
                "must not be set: resource limits are set on the application");

        var connection = spec.Children.ContainsKey(new YamlScalarNode(ConnectionKey))
            ? ParseConnection(Map(spec, ConnectionKey, file, SpecKey), inputs, compose, file)
            : null;

        var web = spec.Children.ContainsKey(new YamlScalarNode(WebKey))
            ? ParseWeb(Map(spec, WebKey, file, SpecKey), compose, file)
            : null;

        var category = OptionalText(metadata, CategoryKey);
        if (category is not null && !TemplateCategories.All.Contains(category))
            throw Error(file, $"{MetadataKey}.{CategoryKey}", $"must be one of {string.Join(", ", TemplateCategories.All)}");

        return new DockerTemplate(name, Text(metadata, TitleKey, file, MetadataKey), Text(metadata, DescriptionKey, file, MetadataKey), version,
            category, OptionalText(metadata, IconKey), inputs, compose, connection, web);
    }

    private static TemplateWeb ParseWeb(YamlMappingNode node, string compose, string file)
    {
        var path = $"{SpecKey}.{WebKey}";
        Keys(node, WebKeys, file, path);
        var service = Text(node, ServiceKey, file, path);
        if (!ComposeServices(compose).Contains(service)) throw Error(file, $"{path}.{ServiceKey}", "must be a service of the compose file");
        var port = Int(node, PortKey, file, path);
        if (port is not (>= 1 and <= MaxPort)) throw Error(file, $"{path}.{PortKey}", $"is required, 1–{MaxPort}");
        return new TemplateWeb(service, port.Value);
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
        if (type is not (TemplateInputType.Select or TemplateInputType.Text) && options.Count > 0)
            throw Error(file, $"{path}.{OptionsKey}", "is only for select or text");
        if (type == TemplateInputType.Secret)
        {
            // Either generated when left empty, or required: a value only the user has (a tunnel token), typed or referenced.
            if (input.Required && input.Generate is not null)
                throw Error(file, $"{path}.{RequiredKey}", "a required secret is typed by the user, never generated: drop generate");
            if (!input.Required && input.Generate is not ({ } g and >= MinGenerate and <= MaxGenerate))
                throw Error(file, $"{path}.{GenerateKey}", $"is required for a secret that is not required, {MinGenerate}–{MaxGenerate}");
            if (input.Default is not null) throw Error(file, $"{path}.{DefaultKey}", "a secret has no default (it is generated or typed)");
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
        // A text's options are suggestions: each one must be a value the input accepts.
        if (type == TemplateInputType.Text && options.FirstOrDefault(o => DockerTemplateRenderer.Problem(input, o) is not null) is { } bad)
            throw Error(file, $"{path}.{OptionsKey}", $"{bad}: {DockerTemplateRenderer.Problem(input, bad)}");
        return input;
    }

    private static TemplateConnection ParseConnection(YamlMappingNode node, IReadOnlyList<TemplateInput> inputs, string compose, string file)
    {
        var path = $"{SpecKey}.{ConnectionKey}";
        Keys(node, ConnectionKeys, file, path);
        var scheme = Text(node, SchemeKey, file, path);
        if (!Scheme().IsMatch(scheme)) throw Error(file, $"{path}.{SchemeKey}", "must be a URL scheme (lowercase)");
        var service = Text(node, ServiceKey, file, path);
        if (!ComposeServices(compose).Contains(service)) throw Error(file, $"{path}.{ServiceKey}", "must be a service of the compose file");
        var port = Int(node, PortKey, file, path);
        if (port is not (>= 1 and <= MaxPort)) throw Error(file, $"{path}.{PortKey}", $"is required, 1–{MaxPort}");

        string? InputOf(string key, bool secret)
        {
            if (OptionalText(node, key) is not { } input) return null;
            var found = inputs.FirstOrDefault(i => i.Name == input);
            if (found is null || (found.Type == TemplateInputType.Secret) != secret)
                throw Error(file, $"{path}.{key}", secret ? "must name a secret input" : "must name an input that is not a secret");
            return input;
        }

        var url = Text(node, UrlKey, file, path);
        foreach (Match match in UrlPlaceholder().Matches(url))
            if (!UrlPlaceholders.Contains(match.Groups[1].Value))
                throw Error(file, $"{path}.{UrlKey}", $"uses unknown placeholder {match.Value} ({string.Join(", ", UrlPlaceholders)})");
        return new TemplateConnection(scheme, service, port.Value, InputOf(UserKey, secret: false), InputOf(DatabaseKey, secret: false),
            InputOf(PasswordKey, secret: true), url);
    }

    /// <summary>The services of a template's compose YAML that declare <c>deploy.resources</c> (already checked to be YAML).</summary>
    private static IEnumerable<string> ServicesDeclaringResources(string compose)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(compose));
        if (stream.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root
            || !root.Children.TryGetValue(new YamlScalarNode(ServicesKey), out var services) || services is not YamlMappingNode map)
            return [];
        return map.Children
            .Where(s => s.Value is YamlMappingNode service
                        && service.Children.TryGetValue(new YamlScalarNode(DockerTemplateRenderer.DeployKey), out var deploy)
                        && deploy is YamlMappingNode deployMap
                        && deployMap.Children.ContainsKey(new YamlScalarNode(DockerTemplateRenderer.ResourcesKey)))
            .Select(s => ((YamlScalarNode)s.Key).Value ?? "")
            .ToList();
    }

    /// <summary>The service names of a template's compose YAML (already checked to be YAML).</summary>
    private static HashSet<string> ComposeServices(string compose)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(compose));
        return stream.Documents.FirstOrDefault()?.RootNode is YamlMappingNode root
               && root.Children.TryGetValue(new YamlScalarNode(ServicesKey), out var services) && services is YamlMappingNode map
            ? map.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value ?? "").ToHashSet(StringComparer.Ordinal)
            : [];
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
