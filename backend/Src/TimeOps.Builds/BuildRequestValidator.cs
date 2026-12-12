using System.Text.RegularExpressions;

namespace TimeOps.Builds;

/// <summary>
/// The rules of a <see cref="BuildRequest"/>, checked before any I/O on the host (spec "Validation"). Every value that
/// reaches the build script passes one of these patterns, so nothing in it can be read as a flag or as shell syntax.
/// </summary>
internal static partial class BuildRequestValidator
{
    public const int MaxTagLength = 128;
    public const int MaxReferenceLength = 255;
    public const int MaxValueLength = 64 * 1024;
    public const int MaxLabelValueLength = 1024;
    /// <summary>Build args, secrets and labels each (the script, values included, is read byte by byte on the host).</summary>
    public const int MaxEntries = 100;

    private const string ContextMissingMessage = "The build context '{0}' is not an existing directory.";
    private const string DockerfilePathMessage = "The Dockerfile path must be relative to the context and stay inside it (no '..').";
    private const string DockerfileMissingMessage = "The Dockerfile '{0}' does not exist in the build context.";
    private const string TagMessage = "The image tag '{0}' is not a valid image reference ([registry[:port]/]name[:tag], lower-case name).";
    private const string TargetMessage = "The target '{0}' is not a valid stage name.";
    private const string PlatformMessage = "The platform '{0}' is not one platform like linux/amd64.";
    private const string BuildArgMessage = "The build arg name '{0}' is not valid (letters, digits, '_'; not starting with a digit).";
    private const string SecretIdMessage = "The secret id '{0}' is not valid (letters, digits, '_', '.', '-').";
    private const string ValueTooLongMessage = "The value of '{0}' is longer than {1} characters.";
    private const string RegistryWithoutPushMessage = "A registry login is only used when the image is pushed.";
    private const string RegistryServerMessage = "The registry server '{0}' is not a host name with an optional port.";
    private const string RegistryLoginMessage = "The registry login needs a username (no ':') and a password, both without line breaks.";
    private const string TooManyMessage = "At most {0} {1} are allowed.";
    private const string BuildArgsName = "build args";
    private const string SecretsName = "secrets";
    private const string LabelsName = "labels";
    private const string RepositoryMessage = "The repository '{0}' is not an image name without a tag.";
    private const string LabelFilterMessage = "The label filter '{0}' is not 'key' or 'key=value' (no spaces).";
    private const string ReferencesMessage = "Give 1 to {0} image references.";
    private const string LabelKeyMessage = "The label key '{0}' is not valid (lower-case letters, digits, '.', '_', '-'; like io.timeops.build).";
    private const string LabelValueMessage = "The value of label '{0}' must be one line of at most {1} characters.";
    private const char CredentialSeparator = ':';
    private const string TimeoutMessage = "The build timeout must be positive.";
    private const string MaxContextMessage = "The context size limit must be positive.";

    private const char PathSeparator = '/';
    private const string ParentSegment = "..";
    private const string CurrentSegment = ".";

    /// <summary>
    /// Docker's reference grammar, simplified: optional registry host (with a dot or a port, or <c>localhost</c>), lower-case
    /// path components, optional tag. No digest (a build produces it).
    /// </summary>
    [GeneratedRegex(@"^(?:(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?)*)(?::[0-9]{1,5})?/)?[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)*(?::[A-Za-z0-9_][A-Za-z0-9_.-]{0,127})?\z")]
    private static partial Regex Reference();

    [GeneratedRegex(@"^[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?)*(?::[0-9]{1,5})?\z")]
    private static partial Regex RegistryHost();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\\z")]
    private static partial Regex Stage();

    [GeneratedRegex("^[a-z0-9]+/[a-z0-9_]+(?:/[a-z0-9]+)?\\z")]
    private static partial Regex OnePlatform();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,127}\\z")]
    private static partial Regex ArgName();

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,128}\\z")]
    private static partial Regex SecretId();

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9._-]{0,126}[a-z0-9])?\\z")]
    private static partial Regex LabelKey();

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9._-]{0,126}[a-z0-9])?(?:=[A-Za-z0-9._:/@+-]{1,256})?\\z")]
    private static partial Regex LabelFilter();

    public static void Validate(BuildRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ContextPath) || !Directory.Exists(request.ContextPath))
            throw Invalid(ContextMissingMessage, request.ContextPath);
        if (!IsInsidePath(request.DockerfilePath)) throw Invalid(DockerfilePathMessage);
        if (!File.Exists(Path.Combine(request.ContextPath, request.DockerfilePath))) throw Invalid(DockerfileMissingMessage, request.DockerfilePath);
        if (request.ImageTag.Length > MaxReferenceLength || !Reference().IsMatch(request.ImageTag)) throw Invalid(TagMessage, request.ImageTag);
        if (request.Target is not null && !Stage().IsMatch(request.Target)) throw Invalid(TargetMessage, request.Target);
        if (request.Platform is not null && !OnePlatform().IsMatch(request.Platform)) throw Invalid(PlatformMessage, request.Platform);
        if (request.BuildArgs.Count > MaxEntries) throw Invalid(TooManyMessage, MaxEntries, BuildArgsName);
        if (request.Secrets.Count > MaxEntries) throw Invalid(TooManyMessage, MaxEntries, SecretsName);
        if (request.Labels.Count > MaxEntries) throw Invalid(TooManyMessage, MaxEntries, LabelsName);
        foreach (var (key, value) in request.Labels)
        {
            if (!LabelKey().IsMatch(key)) throw Invalid(LabelKeyMessage, key);
            if (value.Length > MaxLabelValueLength || HasLineBreak(value)) throw Invalid(LabelValueMessage, key, MaxLabelValueLength);
        }
        foreach (var (name, value) in request.BuildArgs)
        {
            if (!ArgName().IsMatch(name)) throw Invalid(BuildArgMessage, name);
            if (value.Length > MaxValueLength) throw Invalid(ValueTooLongMessage, name, MaxValueLength);
        }
        foreach (var (id, value) in request.Secrets)
        {
            if (!SecretId().IsMatch(id)) throw Invalid(SecretIdMessage, id);
            if (value.Length > MaxValueLength) throw Invalid(ValueTooLongMessage, id, MaxValueLength);
        }
        if (request.Registry is { } registry)
        {
            if (request.Output != BuildOutput.Push) throw Invalid(RegistryWithoutPushMessage);
            if (!RegistryHost().IsMatch(registry.Server)) throw Invalid(RegistryServerMessage, registry.Server);
            if (string.IsNullOrEmpty(registry.Username) || string.IsNullOrEmpty(registry.Password) || HasLineBreak(registry.Username) ||
                registry.Username.Contains(CredentialSeparator) ||
                HasLineBreak(registry.Password))
                throw Invalid(RegistryLoginMessage);
        }
        if (request.Timeout <= TimeSpan.Zero) throw Invalid(TimeoutMessage);
        if (request.MaxContextBytes <= 0) throw Invalid(MaxContextMessage);
    }

    /// <summary>An image query: a repository (a reference without tag) and 0–100 label filters.</summary>
    public static void Validate(ImageQuery query)
    {
        if (query.Repository.Length > MaxReferenceLength || !Reference().IsMatch(query.Repository) || HasTag(query.Repository))
            throw Invalid(RepositoryMessage, query.Repository);
        if (query.LabelFilters.Count > MaxEntries) throw Invalid(TooManyMessage, MaxEntries, LabelsName);
        foreach (var filter in query.LabelFilters)
            if (!LabelFilter().IsMatch(filter)) throw Invalid(LabelFilterMessage, filter);
    }

    /// <summary>References to remove: 1–100, each a valid image reference.</summary>
    public static void ValidateReferences(IReadOnlyCollection<string> references)
    {
        if (references.Count is 0 or > MaxEntries) throw Invalid(ReferencesMessage, MaxEntries);
        foreach (var reference in references)
            if (reference.Length > MaxReferenceLength || !Reference().IsMatch(reference)) throw Invalid(TagMessage, reference);
    }

    /// <summary>A ':' after the last '/' is a tag (a ':' before it is a registry port).</summary>
    private static bool HasTag(string reference) => reference.IndexOf(':', reference.LastIndexOf(PathSeparator) + 1) >= 0;

    /// <summary>A relative path with no empty, <c>.</c> or <c>..</c> segment and no backslash.</summary>
    internal static bool IsInsidePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(PathSeparator) || path.Contains('\\') || HasLineBreak(path)) return false;
        return path.Split(PathSeparator).All(s => s.Length > 0 && s != ParentSegment && s != CurrentSegment);
    }

    private static bool HasLineBreak(string value) => value.Contains('\n') || value.Contains('\r');

    private static BuildException Invalid(string format, params object?[] args) =>
        new(BuildFailure.InvalidRequest, string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args));
}
