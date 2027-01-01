namespace JoinCode.ChatCommands;

/// <summary>
/// /model 交互选择器搜索框的纯函数 — 阈值判定、关键字过滤、按键编辑与选中项夹取。
/// 对齐 Claude Code 2.1.334：可选模型数超过阈值（默认 25）时选择器出现搜索框，输入关键字实时过滤。
/// </summary>
public static class ModelPickerSearch {
    /// <summary>
    /// 是否在该模型清单上启用搜索框 — 总开关开启且条目数超过阈值（默认 25，严格大于）。
    /// </summary>
    /// <param name="enabled">总开关当前是否开启。</param>
    /// <param name="total">过滤前的可选条目总数。</param>
    /// <returns>启用搜索框返回 <see langword="true"/>。</returns>
    public static bool ShouldShow(bool enabled, int total) {
        return enabled && total > FeatureFlagCatalog.GetInt("PickerSearch.Threshold");
    }

    /// <summary>
    /// 按关键字过滤条目 — 忽略大小写匹配 id / 显示名 / 描述；空关键字原样返回全量。
    /// </summary>
    /// <param name="items">过滤前的条目清单。</param>
    /// <param name="keyword">用户输入的关键字（首尾空白忽略）。</param>
    /// <returns>过滤后的条目（保持原顺序）。</returns>
    public static ModelEntry[] Filter(ModelEntry[] items, string? keyword) {
        var trimmed = keyword?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return items;
        return Array.FindAll(items, entry => Matches(entry, trimmed));
    }

    private static bool Matches(ModelEntry entry, string keyword) {
        return entry.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || entry.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || (entry.Description?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>
    /// 把一次按键应用到关键字 — 可打印字符追加，Backspace 删除末字符，控制键不改关键字。
    /// </summary>
    /// <param name="keyword">当前关键字。</param>
    /// <param name="key">终端读到的按键。</param>
    /// <param name="updated">编辑后的关键字（未变时等于 <paramref name="keyword"/>）。</param>
    /// <returns>关键字是否发生变化。</returns>
    public static bool TryEdit(string keyword, ConsoleKeyInfo key, out string updated) {
        updated = keyword;
        if (key.Key == ConsoleKey.Backspace) {
            if (keyword.Length == 0) return false;
            updated = keyword[..^1];
            return true;
        }
        var ch = key.KeyChar;
        if (ch == '\0' || char.IsControl(ch)) return false;
        updated = keyword + ch;
        return true;
    }

    /// <summary>
    /// 夹取选中索引到合法范围 — 过滤结果变短或为空时避免越界。
    /// </summary>
    /// <param name="index">原选中索引。</param>
    /// <param name="total">当前可见条目数。</param>
    /// <returns>夹取后的索引（无可见条目时为 0）。</returns>
    public static int ClampSelection(int index, int total) {
        return total <= 0 ? 0 : Math.Clamp(index, 0, total - 1);
    }
}

/// <summary>
/// 模型选择器搜索框的渲染视图 — <see cref="Keyword"/> 为当前关键字，<see cref="Total"/> 为过滤前总数，
/// <see cref="ShowHint"/> 为提示子开关（匹配计数与无匹配提示）。
/// </summary>
/// <param name="Keyword">当前搜索关键字。</param>
/// <param name="Total">过滤前的条目总数。</param>
/// <param name="ShowHint">是否显示匹配计数与无匹配提示。</param>
public sealed record ModelPickerSearchView(string Keyword, int Total, bool ShowHint);
