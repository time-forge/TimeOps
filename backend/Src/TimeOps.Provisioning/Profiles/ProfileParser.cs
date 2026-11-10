using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace TimeOps.Provisioning.Profiles;

/// <summary>Strict YAML parsing: unknown keys, wrong types and unsupported versions are errors.</summary>
public static partial class ProfileParser
{
    public const string ApiVersion = "timeops/v1";
    public const string Kind = "Profile";
    public const int MaxTimeoutSeconds = 3600;

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugRegex();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    public static Profile Parse(string yaml, string source)
    {
        ProfileDoc doc;
        try
        {
            doc = Deserializer.Deserialize<ProfileDoc>(yaml) ?? throw Error(source, "", "the file is empty");
        }
        catch (YamlException error)
        {
            throw new ProfileFormatException($"{source} (line {error.Start.Line}, column {error.Start.Column}): {Inner(error).Message}", error);
        }

        if (doc.ApiVersion != ApiVersion) throw Error(source, "apiVersion", $"must be '{ApiVersion}'");
        if (doc.Kind != Kind) throw Error(source, "kind", $"must be '{Kind}'");
        var name = doc.Metadata?.Name;
        if (string.IsNullOrWhiteSpace(name)) throw Error(source, "metadata.name", "is required");
        var spec = doc.Spec ?? throw Error(source, "spec", "is required");

        var inputs = new List<ProfileInput>();
        foreach (var (inputName, input) in spec.Inputs ?? [])
        {
            var path = $"spec.inputs.{inputName}";
            if (!IdentifierRegex().IsMatch(inputName)) throw Error(source, path, "must be lowercase letters, digits and '_'");
            var type = input?.Type ?? ProfileInputTypes.String;
            if (!ProfileInputTypes.All.Contains(type)) throw Error(source, $"{path}.type", $"'{type}' is not one of string, int, bool");
            if (input?.Default is { } value && ProfileInputs.TypeError(type, value) is { } problem)
                throw Error(source, $"{path}.default", problem);
            inputs.Add(new ProfileInput(inputName, type, input?.Required ?? false, input?.Default, input?.Sensitive ?? false, input?.Description));
        }

        var steps = new List<ProfileStep>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (step, index) in (spec.Steps ?? []).Select((s, i) => (s, i)))
        {
            var path = $"spec.steps[{index}]";
            if (string.IsNullOrWhiteSpace(step.Name)) throw Error(source, $"{path}.name", "is required");
            if (string.IsNullOrWhiteSpace(step.Run) && string.IsNullOrWhiteSpace(step.Check))
                throw Error(source, path, "needs `run` or `check`");
            var key = string.IsNullOrWhiteSpace(step.Key) ? Slug(step.Name) : step.Key;
            if (!keys.Add(key)) throw Error(source, $"{path}.key", $"duplicate step key '{key}'");
            if (step.Output is { } output && !IdentifierRegex().IsMatch(output))
                throw Error(source, $"{path}.output", "must be lowercase letters, digits and '_'");
            if (step.TimeoutSeconds is < 1 or > MaxTimeoutSeconds)
                throw Error(source, $"{path}.timeoutSeconds", $"must be between 1 and {MaxTimeoutSeconds}");
            steps.Add(new ProfileStep(key, step.Name, Blank(step.Check), Blank(step.Run), step.Become, step.Output, step.Sensitive,
                step.VerifyConnectivity, step.TimeoutSeconds));
        }
        if (steps.Count == 0) throw Error(source, "spec.steps", "needs at least one step");

        return new Profile(name, doc.Metadata!.Description ?? "",
            new ProfileSupports(spec.Supports?.Os ?? [], spec.Supports?.Arch ?? []), inputs, steps,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(yaml))).ToLower(CultureInfo.InvariantCulture)[..16]);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Slug(string name) => NonSlugRegex().Replace(name.ToLowerInvariant(), "-").Trim('-');

    private static Exception Inner(Exception error) => error.InnerException is { } inner ? Inner(inner) : error;

    private static ProfileFormatException Error(string source, string path, string message) =>
        new($"{source}: {(path.Length > 0 ? path + " " : "")}{message}");

    // YAML shape. Unknown keys make YamlDotNet throw (no IgnoreUnmatchedProperties).
    private sealed class ProfileDoc
    {
        public string? ApiVersion { get; set; }
        public string? Kind { get; set; }
        public MetadataDoc? Metadata { get; set; }
        public SpecDoc? Spec { get; set; }
    }

    private sealed class MetadataDoc
    {
        public string? Name { get; set; }
        public string? Description { get; set; }
    }

    private sealed class SpecDoc
    {
        public SupportsDoc? Supports { get; set; }
        public Dictionary<string, InputDoc?>? Inputs { get; set; }
        public List<StepDoc>? Steps { get; set; }
    }

    private sealed class SupportsDoc
    {
        public List<string>? Os { get; set; }
        public List<string>? Arch { get; set; }
    }

    private sealed class InputDoc
    {
        public string? Type { get; set; }
        public bool Required { get; set; }
        public string? Default { get; set; }
        public bool Sensitive { get; set; }
        public string? Description { get; set; }
    }

    private sealed class StepDoc
    {
        public string Name { get; set; } = "";
        public string? Key { get; set; }
        public string? Check { get; set; }
        public string? Run { get; set; }
        public bool Become { get; set; }
        public string? Output { get; set; }
        public bool Sensitive { get; set; }
        public bool VerifyConnectivity { get; set; }
        public int? TimeoutSeconds { get; set; }
    }
}
