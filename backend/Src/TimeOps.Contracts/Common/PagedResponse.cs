namespace TimeOps.Contracts.Common;

/// <summary>One page of a list. <see cref="Page"/> starts at 1; <see cref="Total"/> counts every matching item.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
