using TimeOps.Contracts.ServerFiles;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Features.ServerFiles;

public static class ServerFileMappings
{
    public static ServerDirectoryResponse ToResponse(this SftpListing listing, string homePath, long maxUploadBytes) =>
        new(listing.Path, homePath,
            listing.Entries
                .OrderBy(e => e.Kind != SftpEntryKind.Directory)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Name, StringComparer.Ordinal)
                .Select(ToResponse).ToList(),
            listing.Truncated, maxUploadBytes);

    private static ServerFileResponse ToResponse(SftpEntry e) =>
        new(e.Name, e.Path, ToKind(e.Kind), e.Size, e.ModifiedAt, e.Permissions, e.UserId, e.GroupId);

    private static ServerFileKind ToKind(SftpEntryKind kind) => kind switch
    {
        SftpEntryKind.File => ServerFileKind.File,
        SftpEntryKind.Directory => ServerFileKind.Directory,
        SftpEntryKind.Symlink => ServerFileKind.Symlink,
        _ => ServerFileKind.Other,
    };
}
