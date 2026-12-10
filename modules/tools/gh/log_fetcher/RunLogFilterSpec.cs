/// <summary>日志流过滤条件 — 范围标签、标记集合与过滤级别。</summary>
internal sealed record RunLogFilterSpec(
    string Scope,
    FrozenSet<string>? Markers,
    GitHubLogFilter? FilterLevel);