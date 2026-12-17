using System.Text.RegularExpressions;

namespace TimeOps.Kubernetes.Rendering;

/// <summary>
/// What may stand for a chart on helm's command line. The renderer checks it on every run; callers that validate early
/// (API validators) use the same rule. Mirrored by <c>frontend/src/lib/app-form.ts</c>.
/// </summary>
public static partial class ChartRules
{
    private const char OptionPrefix = '-';
    private const string HttpsScheme = "https://";
    private const string HttpScheme = "http://";
    private const string OciScheme = "oci://";

    /// <summary>
    /// A chart's name in a Helm repository: letters, digits, <c>. _ -</c>, in segments separated by '/', each starting with
    /// a letter or digit. So never an option (<c>--set-file</c> reads files of this host), a path outside or a URL.
    /// </summary>
    public static bool IsValidName(string? chart) => chart is not null && Name().IsMatch(chart);

    /// <summary>helm would read the value as an option, not as a name or reference.</summary>
    internal static bool IsOption(string value) => value.StartsWith(OptionPrefix);

    internal static bool IsRepositoryUrl(string? url) =>
        url is not null && (url.StartsWith(HttpsScheme, StringComparison.Ordinal) || url.StartsWith(HttpScheme, StringComparison.Ordinal));

    internal static bool IsOciReference(string? chart) => chart is not null && chart.StartsWith(OciScheme, StringComparison.Ordinal);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)*\z")]
    private static partial Regex Name();
}
