using System.Collections;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using TimeOps.Provisioning.Modules;

namespace TimeOps.Provisioning.Profiles;

/// <summary>Strict YAML parsing: unknown keys, wrong types and unsupported versions are errors.</summary>
public static partial class ProfileParser
{
    public const string ApiVersion = "timeops/v1";
    public const string Kind = "Profile";
    public const int MaxTimeoutSeconds = 3600;
    /// <summary>Same limits as the stored columns (workspace profiles, runs): a longer name is a profile error, not a crash.</summary>
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;
    /// <summary>
    /// Nesting YamlDotNet may follow while reading a profile (SEC-57): deeper would overflow the stack and stop the process.
    /// The same value as the Kubernetes engine's <c>YamlLimits.MaxDepth</c> (this engine cannot reference it; a test keeps them equal).
    /// </summary>
    public const int MaxDepth = 100;
    /// <summary>Values of one module call, aliases expanded: aliases share one object, a module walking it expands each again.</summary>
    public const int MaxModuleValues = 100_000;
    private const string AliasCycleMessage = "uses an alias inside its own anchor";
    private const string TooManyValuesFormat = "has more than {0} values once its aliases are expanded";

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugRegex();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .WithMaximumRecursion(MaxDepth)
        .WithNodeDeserializer(new ModuleScalarNodeDeserializer(), w => w.OnTop())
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
            throw new ProfileFormatException($"{source} (line {error.Start.Line}, column {error.Start.Column}): {Inner(error).Message}", error,
                (int)error.Start.Line);
        }

        if (doc.ApiVersion != ApiVersion) throw Error(source, "apiVersion", $"must be '{ApiVersion}'");
        if (doc.Kind != Kind) throw Error(source, "kind", $"must be '{Kind}'");
        var name = doc.Metadata?.Name;
        if (string.IsNullOrWhiteSpace(name)) throw Error(source, "metadata.name", "is required");
        if (name.Length > MaxNameLength) throw Error(source, "metadata.name", $"must be at most {MaxNameLength} characters");
        if (doc.Metadata!.Description?.Length > MaxDescriptionLength)
            throw Error(source, "metadata.description", $"must be at most {MaxDescriptionLength} characters");
        var spec = doc.Spec ?? throw Error(source, "spec", "is required");

        var inputs = new List<ProfileInput>();
        foreach (var (inputName, input) in spec.Inputs ?? [])
        {
            var path = $"spec.inputs.{inputName}";
            if (!IdentifierRegex().IsMatch(inputName)) throw Error(source, path, "must be lowercase letters, digits and '_'");
            var type = input?.Type ?? ProfileInputTypes.String;
            if (!ProfileInputTypes.All.Contains(type)) throw Error(source, $"{path}.type", $"'{type}' is not one of string, int, bool");
            // Profiles are code and hold no secrets: a sensitive value is always entered at run time.
            if (input?.Sensitive == true && input.Default is not null)
                throw Error(source, $"{path}.default", "is not allowed on a sensitive input (enter it when running)");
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
            var hasShell = !string.IsNullOrWhiteSpace(step.Run) || !string.IsNullOrWhiteSpace(step.Check);
            if (step.Module is not null && hasShell) throw Error(source, path, "cannot combine module with check/run");
            if (step.Module is null && !hasShell) throw Error(source, path, "needs `run`, `check` or `module`");
            var module = step.Module is null ? null : ParseModule(step.Module, source, $"{path}.module");
            if (step.Retries is < 0 or > ProfileStep.MaxRetries)
                throw Error(source, $"{path}.retries", $"must be between 0 and {ProfileStep.MaxRetries}");
            if (step.DelaySeconds is < 1 or > ProfileStep.MaxDelaySeconds)
                throw Error(source, $"{path}.delaySeconds", $"must be between 1 and {ProfileStep.MaxDelaySeconds}");
            var key = string.IsNullOrWhiteSpace(step.Key) ? Slug(step.Name) : step.Key;
            if (!keys.Add(key)) throw Error(source, $"{path}.key", $"duplicate step key '{key}'");
            if (step.Output is { } output && !IdentifierRegex().IsMatch(output))
                throw Error(source, $"{path}.output", "must be lowercase letters, digits and '_'");
            if (step.TimeoutSeconds is < 1 or > MaxTimeoutSeconds)
                throw Error(source, $"{path}.timeoutSeconds", $"must be between 1 and {MaxTimeoutSeconds}");
            steps.Add(new ProfileStep(key, step.Name, Blank(step.Check), Blank(step.Run), step.Become, step.Output, step.Sensitive,
                step.VerifyConnectivity, step.TimeoutSeconds, module, step.ChangedWhen == false, step.Retries ?? 0,
                step.DelaySeconds ?? ProfileStep.DefaultDelaySeconds));
        }
        if (steps.Count == 0) throw Error(source, "spec.steps", "needs at least one step");

        return new Profile(name, doc.Metadata!.Description ?? "",
            new ProfileSupports(spec.Supports?.Os ?? [], spec.Supports?.Arch ?? []), inputs, steps,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(yaml))).ToLower(CultureInfo.InvariantCulture)[..16]);
    }

    /// <summary>Exactly one module per step; its arguments are parsed strictly by the module itself.</summary>
    private static ModuleCall ParseModule(Dictionary<string, Dictionary<string, object?>?> doc, string source, string path)
    {
        if (doc.Count != 1) throw Error(source, path, "must name exactly one module");
        var (name, args) = doc.Single();
        var module = ModuleCatalog.Find(name) ?? throw Error(source, path, $"'{name}' is not a module");
        CheckValues(args, source, $"{path}.{name}");
        return new ModuleCall(module, module.ParseArgs(new ModuleArgs(args ?? [], source, $"{path}.{name}")));
    }

    /// <summary>
    /// SEC-57: YamlDotNet links an alias inside its own anchor back to the open object (a cycle) and gives every alias
    /// the same object, so the values are walked once here, with the cycle refused and the expanded count limited.
    /// </summary>
    private static void CheckValues(object? values, string source, string path)
    {
        var count = 0;
        var open = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Visit(values);

        void Visit(object? node)
        {
            if (++count > MaxModuleValues)
                throw Error(source, path, string.Format(CultureInfo.InvariantCulture, TooManyValuesFormat, MaxModuleValues));
            if (node is string or not IEnumerable) return;
            if (!open.Add(node)) throw Error(source, path, AliasCycleMessage);
            if (node is IDictionary map)
            {
                foreach (DictionaryEntry entry in map)
                {
                    Visit(entry.Key);
                    Visit(entry.Value);
                }
            }
            else
            {
                foreach (var item in (IEnumerable)node) Visit(item);
            }
            open.Remove(node);
        }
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
        public Dictionary<string, Dictionary<string, object?>?>? Module { get; set; }
        public bool? ChangedWhen { get; set; }
        public int? Retries { get; set; }
        public int? DelaySeconds { get; set; }
    }
}
