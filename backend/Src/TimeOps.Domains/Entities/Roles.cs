namespace TimeOps.Domains.Entities;

/// <summary>
/// The fixed installation-wide roles, seeded on startup; nobody adds, renames or removes a role at runtime. Roles inside a
/// workspace are <see cref="WorkspaceRoles"/> (same table, never granted through <c>user_roles</c>). Values are stored in the database and sent to clients: never change one
/// once released.
/// </summary>
public static class Roles
{
    public const string SystemAdmin = "system admin";

    public static IReadOnlyList<string> All { get; } = [SystemAdmin];
}
