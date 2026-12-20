using System.Globalization;
using System.Text.RegularExpressions;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Application.Features.Docker.Templates;

/// <summary>
/// Checks input values and renders a template's compose YAML: <c>{{ inputs.NAME }}</c> is replaced inside parsed string
/// scalars only (a value can never change the document's structure). A secret input given as <c>${{ secrets.NAME }}</c>
/// stays that reference (a workspace secret); any other secret input becomes the compose variable
/// <c>${TIMEOPS_INPUT_NAME}</c>, its value stored encrypted on the application and written to the env file by each run. An
/// entry (mapping value or list item) referencing an empty optional input is dropped, and a mapping or list it leaves
/// empty goes with it.
/// </summary>
public static partial class DockerTemplateRenderer
{
    private const string NotANumberMessage = "must be a whole number";
    private const string RequiredMessage = "is required";
    private const string NotAnOptionMessage = "must be one of: {0}";
    private const string PatternMessage = "does not have the expected format ({0})";
    private const string TooLongMessage = "must be at most {0} characters";
    private const string MinMessage = "must be at least {0}";
    private const string MaxMessage = "must be at most {0}";
    private const string CarriageReturnMessage = "must not contain a carriage return";
    private const string SecretTooLongMessage = "must be at most {0} bytes";
    private const string ReferenceMessage = "must be a value or exactly one ${{ secrets.NAME }} reference (NAME in UPPER_SNAKE_CASE)";
    private const string VariableInputMessage = "Variables cannot be used in template inputs yet.";
    private const string VariableOpen = "${";
    private const string Dollar = "$";
    private const string EscapedDollar = "$$";
    private const string VariableClose = "}";
    private const string UnknownMessage = "is not an input of this template";
    private const string GeneratedAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>Draws before <see cref="Generate"/> gives up (a pattern the alphabet cannot meet is a template bug).</summary>
    private const int MaxGenerateAttempts = 100;

    /// <summary>Compose keys of a service's resource limits (<c>deploy.resources.limits</c>), applied by Compose v2 without Swarm.</summary>
    public const string ServicesKey = "services";
    public const string DeployKey = "deploy";
    public const string ResourcesKey = "resources";
    public const string LimitsKey = "limits";
    public const string MemoryKey = "memory";
    public const string CpusKey = "cpus";
    public const string ReservationsKey = "reservations";
    public const string MemorySwapKey = "memswap_limit";
    public const string CpuSharesKey = "cpu_shares";
    public const string CpusetKey = "cpuset";
    private const string MebibyteSuffix = "m";
    private const string CoresFormat = "0.##";
    private const decimal MillicoresPerCore = 1000m;

    [GeneratedRegex(@"\{\{\s*inputs\.([a-z][a-z0-9_]*)\s*\}\}")]
    private static partial Regex Reference();

    [GeneratedRegex(@"^\s*\$\{\{\s*secrets\.([A-Z][A-Z0-9_]{0,99})\s*\}\}\s*$")]
    private static partial Regex SecretReference();

    /// <summary>A workspace variable reference anywhere in a value (its <c>$</c> would be escaped, so the text would be deployed as it is).</summary>
    [GeneratedRegex(@"\$\{\{\s*vars\.", RegexOptions.IgnoreCase)]
    private static partial Regex WorkspaceVariableReference();

    /// <summary>The workspace secret a secret input's value names (<c>${{ secrets.NAME }}</c>, the whole value), or null.</summary>
    public static string? ReferencedSecret(string? value) =>
        value is not null && SecretReference().Match(value) is { Success: true } match ? match.Groups[1].Value : null;

    /// <summary>The inputs the compose YAML references (string scalars only).</summary>
    /// <exception cref="YamlException">Not valid YAML.</exception>
    public static IReadOnlySet<string> References(string compose)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in Load(compose).Documents) Collect(document.RootNode, names);
        return names;
    }

    /// <summary>Why <paramref name="value"/> does not fit the input (a user-facing message), or null.</summary>
    public static string? Problem(TemplateInput input, string value)
    {
        if (input.Type != TemplateInputType.Secret && WorkspaceVariableReference().IsMatch(value)) return VariableInputMessage;
        switch (input.Type)
        {
            case TemplateInputType.Number:
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return NotANumberMessage;
                if (input.Min is { } min && number < min) return Format(MinMessage, min);
                if (input.Max is { } max && number > max) return Format(MaxMessage, max);
                return null;
            case TemplateInputType.Select:
                return input.Options.Contains(value) ? null : Format(NotAnOptionMessage, string.Join(", ", input.Options));
            case TemplateInputType.Secret:
                if (ReferencedSecret(value) is not null) return null;
                // A typo in a reference must not become the password.
                if (value.Contains(SecretPlaceholders.Open, StringComparison.Ordinal)) return ReferenceMessage;
                if (!ComposeEnvFile.CanHold(value)) return CarriageReturnMessage;
                if (System.Text.Encoding.UTF8.GetByteCount(value) > DockerTemplateParser.SecretMaxBytes)
                    return Format(SecretTooLongMessage, DockerTemplateParser.SecretMaxBytes);
                // A typed value only (an image that cannot take some characters); a workspace secret is not read here.
                return input.Pattern is { } secretPattern && !Regex.IsMatch(value, secretPattern) ? Format(PatternMessage, secretPattern) : null;
            default:
                if (value.Length > DockerTemplateParser.TextMaxLength) return Format(TooLongMessage, DockerTemplateParser.TextMaxLength);
                return input.Pattern is { } pattern && !Regex.IsMatch(value, pattern) ? Format(PatternMessage, pattern) : null;
        }
    }

    /// <summary>
    /// The non-secret values to store (defaults applied, empty optional inputs left out) and the problems by input name.
    /// Secret inputs are not part of <paramref name="inputs"/>: they come separately (<see cref="SecretProblems"/>).
    /// </summary>
    public static (IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string> Problems) Check(DockerTemplate template,
        IReadOnlyDictionary<string, string?> inputs)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in inputs.Keys.Where(k => template.Inputs.All(i => i.Name != k || i.Type == TemplateInputType.Secret)))
            problems[name] = UnknownMessage;
        foreach (var input in template.Inputs.Where(i => i.Type != TemplateInputType.Secret))
        {
            var given = inputs.GetValueOrDefault(input.Name);
            var value = string.IsNullOrWhiteSpace(given) ? input.Default : given.Trim();
            if (string.IsNullOrEmpty(value))
            {
                if (input.Required) problems[input.Name] = RequiredMessage;
                continue;
            }
            if (Problem(input, value) is { } problem) problems[input.Name] = problem;
            else values[input.Name] = value;
        }
        return (values, problems);
    }

    /// <summary>
    /// Problems of the given secret values (empty values are fine here: generated on create, kept on edit; a required one
    /// left empty is <see cref="MissingRequiredSecrets"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> SecretProblems(DockerTemplate template, IReadOnlyDictionary<string, string?> secrets)
    {
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in secrets)
        {
            var input = template.Inputs.FirstOrDefault(i => i.Name == name && i.Type == TemplateInputType.Secret);
            if (input is null) problems[name] = UnknownMessage;
            else if (!string.IsNullOrEmpty(value) && Problem(input, value) is { } problem) problems[name] = problem;
        }
        return problems;
    }

    /// <summary>
    /// The required secret inputs (a value only the user has, never generated) left without one: not given, not a
    /// reference and not in <paramref name="kept"/> (the inputs that already have a value: referenced or stored on edit).
    /// </summary>
    public static IReadOnlyDictionary<string, string> MissingRequiredSecrets(DockerTemplate template, IReadOnlyDictionary<string, string?> secrets,
        IReadOnlyCollection<string> kept) =>
        template.Inputs
            .Where(i => i.Type == TemplateInputType.Secret && i.Required && string.IsNullOrEmpty(secrets.GetValueOrDefault(i.Name)) && !kept.Contains(i.Name))
            .ToDictionary(i => i.Name, _ => RequiredMessage, StringComparer.Ordinal);

    /// <summary>A random secret value of the input's length (letters and digits: safe in any client and URL).</summary>
    public static string Generate(TemplateInput input)
    {
        // A required secret is typed by the user: callers check MissingRequiredSecrets first.
        if (input.Generate is null) throw new InvalidOperationException($"Input '{input.Name}' is required, never generated.");
        // Drawn again until the value passes the input's own checks: a pattern may ask for a digit, an upper-case and a
        // lower-case letter (SQL Server's password policy), which a random draw misses now and then.
        for (var attempt = 0; attempt < MaxGenerateAttempts; attempt++)
        {
            var value = System.Security.Cryptography.RandomNumberGenerator.GetString(GeneratedAlphabet, input.Generate.Value);
            if (Problem(input, value) is null) return value;
        }
        throw new InvalidOperationException($"No generated value passes the checks of input '{input.Name}'.");
    }

    /// <summary>
    /// The compose YAML with <paramref name="values"/> filled in, the secret inputs referencing a workspace secret
    /// (<paramref name="secretNames"/>: input → secret name) as <c>${{ secrets.NAME }}</c>, and the stored ones
    /// (<paramref name="storedSecrets"/>) as <c>${TIMEOPS_INPUT_NAME}</c>, and <paramref name="limits"/> under every service.
    /// </summary>
    public static string Render(DockerTemplate template, IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> secretNames,
        IReadOnlyCollection<string> storedSecrets, DockerResourceLimits? limits = null)
    {
        var references = secretNames.ToDictionary(s => s.Key, s => SecretPlaceholders.Reference(s.Value), StringComparer.Ordinal);
        foreach (var input in storedSecrets) references[input] = VariableOpen + ComposeEnvFile.InputVariable(input) + VariableClose;
        var stream = Load(template.Compose);
        foreach (var document in stream.Documents)
        {
            Fill(document.RootNode, values, references);
            if (limits is not null) AddLimits(document.RootNode, limits);
        }
        using var writer = new StringWriter();
        stream.Save(writer, assignAnchors: false);
        return writer.ToString();
    }

    /// <summary>Fills the node; true when it must be removed (it references an empty optional input, or became empty).</summary>
    private static bool Fill(YamlNode node, IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> references)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
            {
                var removed = mapping.Children.Where(c => Fill(c.Value, values, references)).Select(c => c.Key).ToList();
                foreach (var key in removed) mapping.Children.Remove(key);
                return removed.Count > 0 && mapping.Children.Count == 0;
            }
            case YamlSequenceNode sequence:
            {
                var removed = sequence.Children.Where(c => Fill(c, values, references)).ToList();
                foreach (var item in removed) sequence.Children.Remove(item);
                return removed.Count > 0 && sequence.Children.Count == 0;
            }
            case YamlScalarNode { Value: { } text } scalar when Reference().IsMatch(text):
            {
                var missing = false;
                var rendered = Reference().Replace(text, match =>
                {
                    var name = match.Groups[1].Value;
                    if (references.TryGetValue(name, out var reference)) return reference;
                    // Compose interpolates `$`: a typed value stays literal (`$$`), and never reads as a secret reference.
                    if (values.TryGetValue(name, out var value)) return value.Replace(Dollar, EscapedDollar, StringComparison.Ordinal);
                    missing = true;
                    return "";
                });
                if (missing) return true;
                scalar.Value = rendered;
                scalar.Style = ScalarStyle.DoubleQuoted; // always a string, whatever the value looks like
                return false;
            }
            default:
                return false;
        }
    }

    private static void Collect(YamlNode node, ISet<string> names)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
                foreach (var child in mapping.Children.Values) Collect(child, names);
                break;
            case YamlSequenceNode sequence:
                foreach (var child in sequence.Children) Collect(child, names);
                break;
            case YamlScalarNode { Value: { } text }:
                foreach (Match match in Reference().Matches(text)) names.Add(match.Groups[1].Value);
                break;
        }
    }

    /// <summary>
    /// Writes <c>deploy.resources.limits</c> (memory <c>&lt;n&gt;m</c>, cpus in cores with up to two decimals) into every service
    /// as parsed nodes; a null field writes nothing. The template's own compose never declares <c>deploy.resources</c> (parser).
    /// </summary>
    private static void AddLimits(YamlNode root, DockerResourceLimits limits)
    {
        if (limits == new DockerResourceLimits(null, null)) return;
        if (root is not YamlMappingNode document || !document.Children.TryGetValue(new YamlScalarNode(ServicesKey), out var services)
            || services is not YamlMappingNode serviceMap) return;
        foreach (var service in serviceMap.Children.Values.OfType<YamlMappingNode>())
        {
            if (limits.MemoryLimitMib is not null || limits.CpuLimitMillicores is not null)
            {
                var limitsNode = Child(Child(Child(service, DeployKey), ResourcesKey), LimitsKey);
                if (limits.MemoryLimitMib is { } mib) limitsNode.Children[new YamlScalarNode(MemoryKey)] = Quoted(Mebibytes(mib));
                if (limits.CpuLimitMillicores is { } millicores) limitsNode.Children[new YamlScalarNode(CpusKey)] = Quoted(Cores(millicores));
            }
            if (limits.MemoryReservationMib is { } reservation)
                Child(Child(Child(service, DeployKey), ResourcesKey), ReservationsKey).Children[new YamlScalarNode(MemoryKey)] =
                    Quoted(Mebibytes(reservation));
            // Docker's memswap_limit is memory plus swap; the application stores the swap alone (-1 = unlimited).
            if (limits.MemorySwapMib is { } swap && limits.MemoryLimitMib is { } memory)
                service.Children[new YamlScalarNode(MemorySwapKey)] = swap == UnlimitedSwapValue
                    ? new YamlScalarNode(UnlimitedSwapValue.ToString(CultureInfo.InvariantCulture))
                    : Quoted(Mebibytes(memory + swap));
            if (limits.CpuShares is { } shares)
                service.Children[new YamlScalarNode(CpuSharesKey)] = new YamlScalarNode(shares.ToString(CultureInfo.InvariantCulture));
            if (limits.Cpuset is { } cpuset) service.Children[new YamlScalarNode(CpusetKey)] = Quoted(cpuset);
        }
    }

    /// <summary><see cref="TimeOps.Domains.Entities.DockerApp.UnlimitedSwap"/>, as compose's <c>memswap_limit</c> takes it.</summary>
    private const int UnlimitedSwapValue = TimeOps.Domains.Entities.DockerApp.UnlimitedSwap;

    private static string Mebibytes(int mib) => mib.ToString(CultureInfo.InvariantCulture) + MebibyteSuffix;

    /// <summary>Millicores as compose's cores: 500 → <c>0.5</c>, 1250 → <c>1.25</c>, 2000 → <c>2</c>.</summary>
    public static string Cores(int millicores) => (millicores / MillicoresPerCore).ToString(CoresFormat, CultureInfo.InvariantCulture);

    private static YamlMappingNode Child(YamlMappingNode parent, string key)
    {
        if (parent.Children.TryGetValue(new YamlScalarNode(key), out var existing) && existing is YamlMappingNode map) return map;
        var created = new YamlMappingNode();
        parent.Children[new YamlScalarNode(key)] = created;
        return created;
    }

    private static YamlScalarNode Quoted(string value) => new(value) { Style = ScalarStyle.DoubleQuoted };

    private static YamlStream Load(string yaml) => YamlLimits.Load(yaml);

    private static string Format(string format, object value) => string.Format(CultureInfo.InvariantCulture, format, value);
}
