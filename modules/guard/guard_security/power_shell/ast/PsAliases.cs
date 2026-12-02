namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 常用别名 → 规范 cmdlet 名映射
/// 使用 Object.Create(null) 等价模式防止原型链污染
/// <para>别名表来自 <c>resources/guard/ps_aliases.yml</c>（加载器 <see cref="PsAliasData"/>），增删别名只改 yml。</para>
/// </summary>
public static class PsAliases {
    /// <summary>
    /// 尝试解析别名为规范 cmdlet 名
    /// </summary>
    public static bool TryResolve(string alias, out string canonical) {
        if (AliasMap.TryGetValue(alias.ToLowerInvariant(), out var result)) {
            canonical = result;
            return true;
        }
        canonical = string.Empty;
        return false;
    }

    /// <summary>
    /// 获取规范名（如果找不到返回原始名的小写形式）
    /// </summary>
    public static string ResolveToCanonical(string name) {
        var lower = name.ToLowerInvariant();
        return AliasMap.TryGetValue(lower, out var canonical) ? canonical : lower;
    }

    /// <summary>
    /// 别名映射表 — 委托 <c>resources/guard/ps_aliases.yml</c> 的 <c>aliases</c> 唯一数据源
    /// </summary>
    private static readonly FrozenDictionary<string, string> AliasMap = PsAliasData.Default.Aliases;
}
