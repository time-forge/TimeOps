using TimeOps.Application.Common;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Features.ServerFiles;

public static class ServerFileErrors
{
    public static class Codes
    {
        public const string NotFound = "SERVER_FILE_NOT_FOUND";
        public const string PermissionDenied = "SERVER_FILE_PERMISSION_DENIED";
        public const string NotADirectory = "SERVER_FILE_NOT_A_DIRECTORY";
        public const string NotAFile = "SERVER_FILE_NOT_A_FILE";
        public const string Exists = "SERVER_FILE_EXISTS";
        public const string DirectoryNotEmpty = "SERVER_FILE_DIRECTORY_NOT_EMPTY";
        public const string Protected = "SERVER_FILE_PROTECTED";
        public const string TooLarge = "SERVER_FILE_TOO_LARGE";
        public const string SessionLimit = "SERVER_FILE_SESSION_LIMIT";
        public const string TransferLimit = "SERVER_FILE_TRANSFER_LIMIT";
        public const string SftpUnavailable = "SERVER_FILE_SFTP_UNAVAILABLE";
        public const string Refused = "SERVER_FILE_REFUSED";
    }

    private const int PayloadTooLarge = 413;
    private const int BadGateway = 502;
    private const long Megabyte = 1024 * 1024;

    public static AppError NotFound(string path) => AppError.NotFound(Codes.NotFound, $"'{path}' does not exist on the server.");

    public static AppError PermissionDenied(string path, string username) =>
        AppError.Forbidden(Codes.PermissionDenied, $"Permission denied: the SSH user '{username}' may not do this with '{path}'.");

    public static AppError NotADirectory(string path) => AppError.BadRequest(Codes.NotADirectory, $"'{path}' is not a folder.");

    public static AppError NotAFile(string path) => AppError.BadRequest(Codes.NotAFile, $"'{path}' is not a regular file.");

    public static AppError Exists(string path) => AppError.Conflict(Codes.Exists, $"'{path}' already exists.");

    public static AppError DirectoryNotEmpty(string path) =>
        AppError.Conflict(Codes.DirectoryNotEmpty, $"The folder '{path}' is not empty.");

    public static AppError Protected(string path) =>
        AppError.BadRequest(Codes.Protected, $"'{path}' cannot be renamed or deleted here.");

    public static AppError TooLarge(long maxBytes) =>
        AppError.WithStatus(PayloadTooLarge, Codes.TooLarge, $"The file is larger than the upload limit of {maxBytes / Megabyte} MB.");

    public static AppError SessionLimit =>
        AppError.Conflict(Codes.SessionLimit, "Too many file sessions are open. Try again in a few minutes.");

    public static AppError TransferLimit =>
        AppError.Conflict(Codes.TransferLimit, "Too many uploads and downloads are running. Try again when one has finished.");

    public static AppError SftpUnavailable(string reason) => AppError.WithStatus(BadGateway, Codes.SftpUnavailable, reason);

    public static AppError Refused(string path) =>
        AppError.WithStatus(BadGateway, Codes.Refused,
            $"The server refused the operation on '{path}' without a reason. The disk may be full or read-only.");

    /// <param name="path">What the user asked for.</param>
    public static AppError From(SftpOperationException error, string path, string username) => error.Failure switch
    {
        SftpFailure.NotFound => NotFound(path),
        SftpFailure.PermissionDenied => PermissionDenied(path, username),
        SftpFailure.NotADirectory => NotADirectory(path),
        SftpFailure.NotAFile => NotAFile(path),
        SftpFailure.AlreadyExists => Exists(path),
        SftpFailure.DirectoryNotEmpty => DirectoryNotEmpty(path),
        SftpFailure.Unavailable => SftpUnavailable(error.Message),
        _ => Refused(path),
    };
}
