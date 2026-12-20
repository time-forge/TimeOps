using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Builds;

public static class BuildErrors
{
    public static class Codes
    {
        public const string NotFound = "BUILD_NOT_FOUND";
        public const string RepositoryNotFound = "BUILD_REPOSITORY_NOT_FOUND";
        public const string HostNotFound = "BUILD_HOST_NOT_FOUND";
        public const string HostBusy = "BUILD_HOST_BUSY";
        public const string NotCancellable = "BUILD_NOT_CANCELLABLE";
        public const string PathNotAllowed = "BUILD_PATH_NOT_ALLOWED";
    }

    public static AppError NotFound(Guid runId) => AppError.NotFound(Codes.NotFound, $"Build '{runId}' was not found.");

    public static AppError RepositoryNotFound(Guid repositoryId) =>
        AppError.NotFound(Codes.RepositoryNotFound, $"Repository '{repositoryId}' was not found.");

    public static AppError HostNotFound(Guid dockerHostId) => AppError.NotFound(Codes.HostNotFound, $"Docker host '{dockerHostId}' was not found.");

    public static AppError HostBusy(string host, string activeImage) =>
        AppError.Conflict(Codes.HostBusy, $"Docker host '{host}' is building '{activeImage}': one build per host at a time. Wait for it or cancel it.");

    /// <param name="message">What a caller that waited for the host says about it (pipelines).</param>
    public static AppError HostStillBusy(string message) => AppError.Conflict(Codes.HostBusy, message);

    public static AppError NotCancellable(string status) =>
        AppError.Conflict(Codes.NotCancellable, $"The build is {status}: only queued or running builds can be cancelled.");

    public static AppError PathNotAllowed =>
        AppError.BadRequest(Codes.PathNotAllowed,
            "This directory cannot be built: it must exist inside one of the directories allowed by the administrator (Builds:PathRoots).");
}
