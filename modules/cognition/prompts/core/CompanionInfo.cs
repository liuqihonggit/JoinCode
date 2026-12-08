namespace Core.Prompts;

/// <summary>伴侣（Buddy）信息 — 提示词 companion 章节的名称与物种。</summary>
public sealed record CompanionInfo {
    /// <summary>伴侣名称。</summary>
    public string? Name { get; init; }

    /// <summary>伴侣物种。</summary>
    public string? Species { get; init; }
}
