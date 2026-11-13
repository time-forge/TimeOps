using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Audit;

public static class AuditErrors
{
    public static class Codes
    {
        public const string CursorInvalid = "AUDIT_CURSOR_INVALID";
    }

    public static AppError CursorInvalid =>
        AppError.BadRequest(Codes.CursorInvalid, "The page cursor is not valid. Reload the audit log.");
}
