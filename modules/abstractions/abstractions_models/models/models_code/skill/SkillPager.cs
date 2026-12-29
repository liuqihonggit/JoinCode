namespace JoinCode.Abstractions.Models.Skill;

/// <summary>分页结果 — 当前页条目、页码、页大小与总数/总页数。</summary>
/// <typeparam name="T">条目类型。</typeparam>
public sealed record SkillPage<T> {
    /// <summary>当前页条目（页越界时为空）。</summary>
    public required IReadOnlyList<T> Items { get; init; }

    /// <summary>当前页码（从 1 起）。</summary>
    public required int Page { get; init; }

    /// <summary>每页条数。</summary>
    public required int PageSize { get; init; }

    /// <summary>分页前条目总数。</summary>
    public required int TotalCount { get; init; }

    /// <summary>总页数（空集合为 0）。</summary>
    public required int TotalPages { get; init; }

    /// <summary>是否存在上一页。</summary>
    public bool HasPrevious => Page > 1;

    /// <summary>是否存在下一页。</summary>
    public bool HasNext => Page < TotalPages;
}

/// <summary>
/// 技能目录分页纯函数 — 各技能列表出口共用同一套切片与页大小边界（ADR 0264）。
/// </summary>
public static class SkillPager {
    /// <summary>文本/交互列表默认每页条数。</summary>
    public const int DefaultPageSize = 20;

    /// <summary>模型工具列表默认每页条数。</summary>
    public const int ToolDefaultPageSize = 50;

    /// <summary>每页条数硬上限。</summary>
    public const int MaxPageSize = 200;

    /// <summary>判断每页条数是否在允许范围（1..<see cref="MaxPageSize"/>）。</summary>
    /// <param name="pageSize">待校验的每页条数。</param>
    /// <returns>合法返回 true。</returns>
    public static bool IsValidPageSize(int pageSize) => pageSize >= 1 && pageSize <= MaxPageSize;

    /// <summary>切出指定页；页码小于 1 按 1 处理，页大小按 1..<see cref="MaxPageSize"/> 截断。</summary>
    /// <typeparam name="T">条目类型。</typeparam>
    /// <param name="items">完整条目列表。</param>
    /// <param name="page">页码（从 1 起）。</param>
    /// <param name="pageSize">每页条数。</param>
    /// <returns>分页结果；页码越界时 <see cref="SkillPage{T}.Items"/> 为空。</returns>
    public static SkillPage<T> Slice<T>(IReadOnlyList<T> items, int page, int pageSize) {
        var normalizedPage = page < 1 ? 1 : page;
        var normalizedPageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var totalCount = items.Count;
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)normalizedPageSize);
        if (totalPages == 0 || normalizedPage > totalPages) {
            return new SkillPage<T> {
                Items = Array.Empty<T>(),
                Page = normalizedPage,
                PageSize = normalizedPageSize,
                TotalCount = totalCount,
                TotalPages = totalPages,
            };
        }

        var skip = (normalizedPage - 1) * normalizedPageSize;
        var take = Math.Min(normalizedPageSize, totalCount - skip);
        var pageItems = new T[take];
        for (var i = 0; i < take; i++) {
            pageItems[i] = items[skip + i];
        }
        return new SkillPage<T> {
            Items = pageItems,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount,
            TotalPages = totalPages,
        };
    }
}
