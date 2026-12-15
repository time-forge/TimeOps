using TimeOps.Application.Features.Servers;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.ServerFiles;

/// <summary>Audit entries of a server's files, on the server's own history. Details name paths, never content.</summary>
public static class ServerFileAudit
{
    /// <summary>Detail keys (stable: stored and filtered on).</summary>
    public static class Details
    {
        public const string Path = "path";
        public const string NewName = "newName";
        public const string Recursive = "recursive";
        public const string Replaced = "replaced";
        public const string Size = "size";
    }

    /// <summary>Longer paths are cut, so the details still fit their column.</summary>
    private const int MaxPath = 1000;

    public static AuditEntry DirectoryCreated(Server server, string path) =>
        Entry(server, AuditActions.ServerDirectoryCreate, AuditOutcome.Succeeded, path);

    public static AuditEntry Renamed(Server server, string path, string newName) =>
        Entry(server, AuditActions.ServerFileRename, AuditOutcome.Succeeded, path, (Details.NewName, newName));

    /// <param name="outcome">Failed: a recursive delete stopped on the way, part of the folder may be gone.</param>
    public static AuditEntry Deleted(Server server, string path, bool recursive, AuditOutcome outcome) =>
        Entry(server, AuditActions.ServerFileDelete, outcome, path, (Details.Recursive, recursive));

    public static AuditEntry Uploaded(Server server, string path, long? size, bool replaced) =>
        Entry(server, AuditActions.ServerFileUpload, AuditOutcome.Succeeded, path, (Details.Size, size), (Details.Replaced, replaced));

    public static AuditEntry Downloaded(Server server, string path, long? size) =>
        Entry(server, AuditActions.ServerFileDownload, AuditOutcome.Succeeded, path, (Details.Size, size));

    private static AuditEntry Entry(Server server, string action, AuditOutcome outcome, string path,
        params (string Key, object? Value)[] more)
    {
        var details = more.ToDictionary(d => d.Key, d => d.Value);
        details[Details.Path] = path.Length > MaxPath ? path[..MaxPath] : path;
        return new AuditEntry(server.WorkspaceId, AuditCategory.Server, action, outcome, ServerAudit.TargetType, server.Id.ToString(),
            server.Name, null, details);
    }
}
