using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Charts;

public static class ChartErrors
{
    public static class Codes
    {
        public const string RepoUrlInvalid = "CHART_REPO_URL_INVALID";
        public const string RepoUnreachable = "CHART_REPO_UNREACHABLE";
        public const string RepoNotFound = "CHART_REPO_NOT_FOUND";
        public const string RepoTooLarge = "CHART_REPO_TOO_LARGE";
        public const string RepoInvalid = "CHART_REPO_INVALID";
        public const string ChartNotFound = "CHART_NOT_FOUND";
        public const string VersionNotFound = "CHART_VERSION_NOT_FOUND";
    }

    private const int BadGateway = 502;

    public static AppError RepoUrlInvalid =>
        AppError.BadRequest(Codes.RepoUrlInvalid, "Enter the repository's http(s) URL, without a user name or password (e.g. https://charts.jetstack.io).");

    /// <summary><paramref name="reason"/> comes from the reader: a host and a status at most, never response content.</summary>
    public static AppError RepoUnreachable(string reason) =>
        AppError.WithStatus(BadGateway, Codes.RepoUnreachable, $"The repository could not be read: {reason}");

    public static AppError RepoNotFound(string reason) =>
        AppError.WithStatus(BadGateway, Codes.RepoNotFound, $"No Helm repository there: {reason} Check the URL (it serves index.yaml).");

    public static AppError RepoTooLarge(string reason) =>
        AppError.WithStatus(BadGateway, Codes.RepoTooLarge, $"The repository's response is too large: {reason}");

    public static AppError RepoInvalid(string reason) =>
        AppError.WithStatus(BadGateway, Codes.RepoInvalid, reason);

    public static AppError ChartNotFound(string name) =>
        AppError.NotFound(Codes.ChartNotFound, $"The repository has no chart '{name}'.");

    public static AppError VersionNotFound(string name, string version) =>
        AppError.NotFound(Codes.VersionNotFound, $"Chart '{name}' has no version '{version}'.");
}
