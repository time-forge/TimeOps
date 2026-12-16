namespace TimeOps.Domains.Entities;

/// <summary>
/// The fixed installation-wide roles, seeded on startup. Roles inside a workspace are <see cref="WorkspaceRoles"/> and the
/// ones system admins add (same table, never granted through <c>user_roles</c>). Values are stored in the database and
/// sent to clients: never change one once released.
/// </summary>
public static class Roles
{
    public const string SystemAdmin = "system admin";

    public static IReadOnlyList<string> All { get; } = [SystemAdmin];

    /// <summary>Every role that ships with TimeOps: nobody renames or deletes one.</summary>
    public static IReadOnlyList<string> System { get; } = [SystemAdmin, .. WorkspaceRoles.All];
}
