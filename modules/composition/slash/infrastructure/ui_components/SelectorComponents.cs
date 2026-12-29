namespace JoinCode.Cli;

// ─── Selector ───

/// <summary>选择器当前页在可见集合中的区间（起始下标与条数）。</summary>
/// <param name="Start">起始下标（0 起）。</param>
/// <param name="Count">本页条数。</param>
public sealed record SelectorPageRange(int Start, int Count);

/// <summary>
/// 选择器分页纯函数 — 页数/当前页区间/翻页键解析（供 <see cref="Selector{T}"/> 与单测使用）。
/// </summary>
public static class SelectorPagination {
    /// <summary>计算总页数；pageSize &lt;= 0 视为不分页（返回 1 页）。</summary>
    /// <param name="itemCount">可见条目总数。</param>
    /// <param name="pageSize">每页条数（0 表示不分页）。</param>
    /// <returns>总页数（至少 1）。</returns>
    public static int GetPageCount(int itemCount, int pageSize) {
        if (pageSize <= 0) return 1;
        return Math.Max(1, (int)Math.Ceiling(itemCount / (double)pageSize));
    }

    /// <summary>取指定页在可见集合中的起始下标与条数（越界页码夹回有效页）。</summary>
    /// <param name="itemCount">可见条目总数。</param>
    /// <param name="page">页码（从 1 起）。</param>
    /// <param name="pageSize">每页条数（0 表示不分页）。</param>
    /// <returns>起始下标与条数。</returns>
    public static SelectorPageRange GetRange(int itemCount, int page, int pageSize) {
        if (pageSize <= 0) return new SelectorPageRange(0, itemCount);
        var pageCount = GetPageCount(itemCount, pageSize);
        var safePage = Math.Clamp(page, 1, pageCount);
        var start = (safePage - 1) * pageSize;
        return new SelectorPageRange(start, Math.Min(pageSize, Math.Max(0, itemCount - start)));
    }

    /// <summary>解析翻页键（n/&gt; 下一页、p/&lt; 上一页）；仅多页时生效，返回目标页（已在首页/末页时返回当前页）。</summary>
    /// <param name="input">用户输入（已 Trim）。</param>
    /// <param name="page">当前页。</param>
    /// <param name="pageCount">总页数。</param>
    /// <param name="pageSize">每页条数（0 表示不分页）。</param>
    /// <returns>目标页；不是翻页键或未分页时为 null。</returns>
    public static int? GetNavigationTarget(string input, int page, int pageCount, int pageSize) {
        if (pageSize <= 0 || pageCount <= 1) return null;
        if (input is "n" or "N" or ">" or "下一页") return Math.Min(page + 1, pageCount);
        if (input is "p" or "P" or "<" or "上一页") return Math.Max(page - 1, 1);
        return null;
    }
}

/// <summary>
/// 交互式选择器 — CLI 简化版，使用数字选择替代 TUI 上下键
/// </summary>
public sealed class Selector<T> {
    private readonly string _title;
    private readonly (T Item, string DisplayText, string SearchKey, string DetailText)[] _items;
    private readonly bool _enableSearch;
    private readonly int _pageSize;
    private readonly int _initialPage;

    /// <summary>
    /// 构造选择器实例，使用预格式化的项元组数组
    /// </summary>
    /// <param name="title">选择器标题</param>
    /// <param name="items">项元组数组，每项包含原始对象、显示文本、搜索键</param>
    public Selector(string title, (T Item, string DisplayText, string SearchKey)[] items) {
        _title = title;
        _items = items.Select(i => (i.Item, i.DisplayText, i.SearchKey, string.Empty)).ToArray();
        _pageSize = 0;
        _initialPage = 1;
    }

    /// <summary>
    /// 构造选择器实例，使用显示选择器和可选搜索选择器从原始项数组生成项元组
    /// </summary>
    /// <param name="title">选择器标题</param>
    /// <param name="items">原始项数组</param>
    /// <param name="displaySelector">将项转换为显示文本的委托（主行）</param>
    /// <param name="searchSelector">将项转换为搜索键的可选委托，缺省时使用显示文本</param>
    /// <param name="enableSearch">是否启用关键字过滤（TASK069-C2 — 输入非数字即按关键字过滤后重列）</param>
    /// <param name="detailSelector">将项转换为副行文本的可选委托（TASK069-C1 — dim 缩进打印在主行下方，缺省不占行）</param>
    /// <param name="pageSize">每页条数；0 表示不分页（既有调用方行为），开启后仅渲染当前页并支持 n/p 翻页</param>
    /// <param name="initialPage">初始页码（从 1 起；越界时夹到有效页范围）</param>
    public Selector(string title, T[] items, Func<T, string> displaySelector, Func<T, string>? searchSelector = null, bool enableSearch = false, Func<T, string>? detailSelector = null, int pageSize = 0, int initialPage = 1) {
        _title = title;
        _items = items.Select(i => (i, displaySelector(i), searchSelector?.Invoke(i) ?? displaySelector(i), detailSelector?.Invoke(i) ?? string.Empty)).ToArray();
        _enableSearch = enableSearch;
        _pageSize = pageSize > 0 ? pageSize : 0;
        _initialPage = initialPage < 1 ? 1 : initialPage;
    }

    /// <summary>
    /// 异步显示选择器并等待用户输入 — 数字即选中；启用搜索时非数字输入按关键字过滤后重新列出
    /// （空回车/Esc 取消，过滤不改变取消语义）；传入 pageSize 时只渲染当前页，输入 n/&gt; 下一页、p/&lt; 上一页。
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>选择结果，包含选中项或取消标志</returns>
    public async Task<SelectorResult<T>> ShowAsync(CancellationToken ct = default) {
        await Task.CompletedTask.ConfigureAwait(false);

        var visible = _items;
        string? keyword = null;
        var page = _initialPage;
        while (true) {
            var pageCount = GetPageCount(visible.Length);
            page = Math.Clamp(page, 1, pageCount);
            var pageItems = GetPageItems(visible, page);

            PrintList(pageItems, visible.Length, keyword, page, pageCount);
            TerminalHelper.WriteRawReal(BuildPrompt(pageItems.Length, visible.Length, pageCount));

            if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                return new SelectorResult<T> { Cancelled = true };
            }

            string? input;
            try {
                input = TerminalHelper.ReadLine();
            } catch {
                return new SelectorResult<T> { Cancelled = true };
            }

            if (string.IsNullOrWhiteSpace(input)) {
                return new SelectorResult<T> { Cancelled = true };
            }

            var trimmed = input.Trim();
            if (int.TryParse(trimmed, out var index) && index >= 1 && index <= pageItems.Length) {
                return new SelectorResult<T> { Selected = pageItems[index - 1].Item, Cancelled = false };
            }

            var targetPage = GetNavigationTarget(trimmed, page, pageCount);
            if (targetPage.HasValue) {
                if (targetPage.Value == page) {
                    TerminalHelper.WriteLineReal($"{TerminalColors.Muted}  已在{(targetPage.Value == 1 ? "第一页" : "最后一页")}{AnsiStyleEnumConstants.Reset}");
                    continue;
                }
                page = targetPage.Value;
                continue;
            }

            if (!_enableSearch) {
                return new SelectorResult<T> { Cancelled = true };
            }

            // 非数字 → 当作过滤关键字（再次循环重列；命中 0 项时提示后可继续改关键字）
            keyword = trimmed;
            visible = SelectorFilter.Apply(_items, static entry => entry.SearchKey, keyword);
            page = 1;
        }
    }

    private int GetPageCount(int itemCount) => SelectorPagination.GetPageCount(itemCount, _pageSize);

    private (T Item, string DisplayText, string SearchKey, string DetailText)[] GetPageItems(
        (T Item, string DisplayText, string SearchKey, string DetailText)[] visible, int page) {
        if (_pageSize <= 0) return visible;
        var range = SelectorPagination.GetRange(visible.Length, page, _pageSize);
        if (range.Count <= 0) return [];
        var pageItems = new (T Item, string DisplayText, string SearchKey, string DetailText)[range.Count];
        Array.Copy(visible, range.Start, pageItems, 0, range.Count);
        return pageItems;
    }

    private int? GetNavigationTarget(string input, int page, int pageCount)
        => SelectorPagination.GetNavigationTarget(input, page, pageCount, _pageSize);

    private string BuildPrompt(int pageItemCount, int visibleCount, int pageCount) {
        var range = visibleCount == 0
            ? "无匹配，请输入新关键字"
            : $"请输入选择 (1-{pageItemCount})";
        if (pageCount > 1) {
            return $"{range}，n 下一页 / p 上一页，或输入关键字过滤（空回车取消）: ";
        }
        return _enableSearch
            ? $"{range}，或输入关键字过滤（空回车取消）: "
            : $"{range}（Esc 取消）: ";
    }

    /// <summary>列出当前页可见项（过滤态与分页态追加来源提示行 — 让用户知道当前看到的是子集）。</summary>
    private void PrintList(
        (T Item, string DisplayText, string SearchKey, string DetailText)[] pageItems,
        int visibleCount,
        string? keyword,
        int page,
        int pageCount) {
        TerminalHelper.WriteLineReal();
        TerminalHelper.WriteLineReal($"{AnsiStyleEnumConstants.Bold}{_title}{AnsiStyleEnumConstants.Reset}");
        if (keyword is not null) {
            var hint = visibleCount == 0
                ? $"  过滤「{keyword}」无匹配，可换个关键字"
                : $"  过滤「{keyword}」：{visibleCount}/{_items.Length} 项";
            TerminalHelper.WriteLineReal($"{TerminalColors.Muted}{hint}{AnsiStyleEnumConstants.Reset}");
        }
        if (pageCount > 1) {
            TerminalHelper.WriteLineReal($"{TerminalColors.Muted}  第 {page}/{pageCount} 页 · 共 {visibleCount} 项 · 每页 {_pageSize} 条{AnsiStyleEnumConstants.Reset}");
        }

        TerminalHelper.WriteLineReal();

        for (var i = 0; i < pageItems.Length; i++) {
            TerminalHelper.WriteLineReal($"  {TerminalColors.Muted}{i + 1}.{AnsiStyleEnumConstants.Reset} {pageItems[i].DisplayText}");
            if (pageItems[i].DetailText.Length > 0) {
                TerminalHelper.WriteLineReal($"     {TerminalColors.Muted}{pageItems[i].DetailText}{AnsiStyleEnumConstants.Reset}");
            }
        }

        TerminalHelper.WriteLineReal();
    }
}

/// <summary>
/// 选择器结果
/// </summary>
public sealed class SelectorResult<T> {
    /// <summary>
    /// 选中的项，取消时为默认值
    /// </summary>

    [AllowNull]
    public T Selected { get; init; } = default;

    /// <summary>
    /// 是否已取消选择
    /// </summary>
    public required bool Cancelled { get; init; }
}