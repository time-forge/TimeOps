namespace TimeOps.Domains.Entities;

/// <summary>
/// The fixed roles of a workspace member (the installation-wide role is <see cref="Roles.SystemAdmin"/>). Values are
/// stored in the database and sent to clients: never change one once released.
/// </summary>
public static class WorkspaceRoles
{
    public const string Admin = "admin";
    public const string User = "user";

    /// <summary>The ids of their rows in <c>roles</c>, the same in every installation (the migration inserts them).</summary>
    public static readonly Guid AdminId = new("019b2000-0000-7000-8000-000000000001");
    public static readonly Guid UserId = new("019b2000-0000-7000-8000-000000000002");

    public static IReadOnlyList<string> All { get; } = [Admin, User];

    public static Guid IdOf(string role) => role switch
    {
        Admin => AdminId,
        User => UserId,
        _ => throw new ArgumentException($"'{role}' is not a workspace role.", nameof(role)),
    };

    public static string NameOf(Guid roleId) =>
        roleId == AdminId ? Admin
        : roleId == UserId ? User
        : throw new ArgumentException($"'{roleId}' is not a workspace role.", nameof(roleId));
}
