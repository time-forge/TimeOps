namespace TimeOps.Contracts.Common;

/// <summary>Limits shared by every paged list (<c>?page=&amp;pageSize=&amp;search=</c>).</summary>
public static class Paging
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;
    /// <summary>Keeps (page - 1) * pageSize far from int overflow.</summary>
    public const int MaxPage = 100_000;
    public const int SearchMaxLength = 200;

    /// <summary>The enum member named <paramref name="name"/> (case-insensitive), or null; numbers are not names.</summary>
    public static T? ParseName<T>(string? name) where T : struct, Enum =>
        Enum.GetValues<T>().Cast<T?>().FirstOrDefault(v => string.Equals(v.ToString(), name, StringComparison.OrdinalIgnoreCase));
}
