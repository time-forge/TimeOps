using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Apps;

public static class AppRunErrors
{
    public static class Codes
    {
        public const string NotFound = "APP_RUN_NOT_FOUND";
        public const string NotCancellable = "APP_RUN_NOT_CANCELLABLE";
        public const string OtherApplication = "APP_RUN_OTHER_APPLICATION";
    }

    public static AppError NotFound(Guid runId) =>
        AppError.NotFound(Codes.NotFound, $"Application run '{runId}' was not found.");

    public static AppError NotCancellable(string status) =>
        AppError.Conflict(Codes.NotCancellable, $"The run is {status}: only queued or running runs can be cancelled.");

    public static AppError OtherApplication(Guid runId) =>
        AppError.BadRequest(Codes.OtherApplication, $"Run '{runId}' belongs to another application.");
}
