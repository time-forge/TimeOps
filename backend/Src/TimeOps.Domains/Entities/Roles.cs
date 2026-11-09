namespace TimeOps.Domains.Entities;

/// <summary>
/// The fixed role list, seeded on startup. Values are stored in the database and sent to clients: never change one
/// once released.
/// </summary>
public static class Roles
{
    public const string Dev = "dev";
    public const string Admin = "admin";
    public const string SystemAdmin = "system admin";
    public const string User = "user";

    public static IReadOnlyList<string> All { get; } = [Dev, Admin, SystemAdmin, User];
}
