namespace BuildingBlocks.Pagination;

/// <summary>
/// The list response shape of the API conventions: <c>{ items, page, pageSize, totalCount }</c>.
/// </summary>
public sealed record PageResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public const int MaxPageSize = 100;

    /// <summary>Page at least 1, page size between 1 and <see cref="MaxPageSize"/>.</summary>
    /// <summary>A page past the end: no items, the real total.</summary>
    public static PageResponse<T> Empty(int page, int pageSize, int totalCount) => new([], page, pageSize, totalCount);

    public static (int Page, int PageSize) Normalize(int page, int pageSize) =>
        (Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize));
}
