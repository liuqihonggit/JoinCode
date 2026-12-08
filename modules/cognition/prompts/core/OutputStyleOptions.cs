namespace Core.Prompts;

/// <summary>输出风格配置 — 风格名与用户级/项目级双层目录。</summary>
public sealed record OutputStyleOptions {
    /// <summary>输出风格名（内建 explanatory/learning 或自定义）。</summary>
    public string? Name { get; init; }

    /// <summary>用户级风格目录（null 时仅查项目级）。</summary>
    public string? UserDir { get; init; }

    /// <summary>项目级风格目录（null 时仅查用户级）。</summary>
    public string? ProjectDir { get; init; }
}
