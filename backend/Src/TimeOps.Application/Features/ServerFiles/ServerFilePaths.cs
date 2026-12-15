using System.Text;

namespace TimeOps.Application.Features.ServerFiles;

/// <summary>Paths on a server (POSIX): absolute, as the user typed or clicked them. The server checks the rights.</summary>
public static class ServerFilePaths
{
    public const int PathMaxLength = 4096;

    /// <summary>Bytes, not characters: the limit of Linux file systems.</summary>
    public const int NameMaxBytes = 255;

    public const string Root = "/";
    private const char Separator = '/';
    private const string Self = ".";
    private const string Parent = "..";

    public static bool IsValid(string? path) =>
        path is not null && path.Length <= PathMaxLength && path.StartsWith(Separator) && !path.Contains('\0');

    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name is not (Self or Parent) && !name.Contains(Separator) && !name.Contains('\0')
        && Encoding.UTF8.GetByteCount(name) <= NameMaxBytes;

    /// <summary><c>/a//b/./c/../</c> → <c>/a/b</c>.</summary>
    public static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split(Separator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == Self) continue;
            if (part != Parent) parts.Add(part);
            else if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
        }
        return Root + string.Join(Separator, parts);
    }

    public static string Join(string directory, string name) => directory == Root ? Root + name : directory + Separator + name;

    public static string NameOf(string path) => path[(path.LastIndexOf(Separator) + 1)..];

    public static string ParentOf(string path) => path.LastIndexOf(Separator) is var at and > 0 ? path[..at] : Root;
}
