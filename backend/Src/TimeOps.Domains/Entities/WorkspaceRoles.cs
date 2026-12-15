namespace TimeOps.Domains.Entities;

/// <summary>
/// The fixed roles of a workspace member (the installation-wide role is <see cref="Roles.SystemAdmin"/>). Values are
/// stored in the database and sent to clients: never change one once released.
/// </summary>
public static class WorkspaceRoles
{
    public const string Admin = "admin";
    public const string User = "user";

    public const int MaxLength = 20;

    public static IReadOnlyList<string> All { get; } = [Admin, User];
}
