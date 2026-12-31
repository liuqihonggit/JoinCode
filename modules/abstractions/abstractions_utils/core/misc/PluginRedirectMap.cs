namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 插件重定向表解析 — 对齐 Claude Code 2.1.352 <c>pluginRedirects</c>：
/// 组织把用户从旧插件名迁到受管副本时，保留其启用状态。jcc 侧落在配置键
/// <c>plugins.redirects</c>（JSON 字符串数组，每项 <c>旧名=新名</c>）。
/// </summary>
public static class PluginRedirectMap {
    private const char EntrySeparator = '=';

    /// <summary>
    /// 在重定向表里查 <paramref name="name"/> 的目标插件名。
    /// </summary>
    /// <param name="entries">重定向条目（每项 <c>旧名=新名</c>；null / 空表示无重定向）。</param>
    /// <param name="name">当前插件名。</param>
    /// <returns>命中的目标插件名；未命中返回 null。</returns>
    public static string? ResolveTarget(IReadOnlyList<string>? entries, string name) {
        if (entries is null || entries.Count == 0 || string.IsNullOrWhiteSpace(name))
            return null;

        foreach (var entry in entries) {
            if (string.IsNullOrWhiteSpace(entry))
                continue;
            var separator = entry.IndexOf(EntrySeparator);
            if (separator <= 0 || separator >= entry.Length - 1)
                continue;
            var from = entry[..separator].Trim();
            var to = entry[(separator + 1)..].Trim();
            if (from.Length == 0 || to.Length == 0)
                continue;
            if (string.Equals(from, name, StringComparison.OrdinalIgnoreCase))
                return to;
        }
        return null;
    }
}
