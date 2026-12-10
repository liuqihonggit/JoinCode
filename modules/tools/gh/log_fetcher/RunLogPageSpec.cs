/// <summary>日志流分页与刷新选项。</summary>
internal sealed record RunLogPageSpec(
    int MaxLines,
    string? Hint = null,
    int SkipLines = 0,
    bool WantRefresh = false,
    bool ForceSmartStart = false,
    int? ContextOverride = null);