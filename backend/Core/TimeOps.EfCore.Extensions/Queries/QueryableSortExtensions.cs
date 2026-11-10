using Microsoft.EntityFrameworkCore;

namespace TimeOps.EfCore.Extensions.Queries;

public static class QueryableSortExtensions
{
    /// <summary>
    /// Orders by a property named at run time (a list's <c>sortBy</c>). The first letter is upper-cased, so the JSON field
    /// name works (<c>createdAt</c> → <c>CreatedAt</c>). No allowlist: a name that is not a mapped property fails in EF
    /// (the frontend only sends known fields). Add a <c>ThenBy(Id)</c> so pages stay stable.
    /// </summary>
    public static IOrderedQueryable<T> OrderByProperty<T>(this IQueryable<T> query, string property, bool descending)
    {
        var name = char.ToUpperInvariant(property[0]) + property[1..];
        return descending
            ? query.OrderByDescending(e => EF.Property<object>(e!, name))
            : query.OrderBy(e => EF.Property<object>(e!, name));
    }
}
