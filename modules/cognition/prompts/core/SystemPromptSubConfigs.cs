namespace Core.Prompts;

/// <summary>工具可用性开关组 — 系统提示词按需注入对应工具指南。</summary>
public sealed record ToolAvailability {
    /// <summary>启用 Todo 工具。</summary>
    public bool Todo { get; init; }

    /// <summary>启用 Task 工具。</summary>
    public bool Task { get; init; }

    /// <summary>启用团队工具。</summary>
    public bool Team { get; init; }

    /// <summary>启用消息发送工具。</summary>
    public bool SendMessage { get; init; }
}

/// <summary>输出风格配置 — 风格名与用户级/项目级双层目录。</summary>
public sealed record OutputStyleOptions {
    /// <summary>输出风格名（内建 explanatory/learning 或自定义）。</summary>
    public string? Name { get; init; }

    /// <summary>用户级风格目录（null 时仅查项目级）。</summary>
    public string? UserDir { get; init; }

    /// <summary>项目级风格目录（null 时仅查用户级）。</summary>
    public string? ProjectDir { get; init; }
}

/// <summary>伴侣（Buddy）信息 — 提示词 companion 章节的名称与物种。</summary>
public sealed record CompanionInfo {
    /// <summary>伴侣名称。</summary>
    public string? Name { get; init; }

    /// <summary>伴侣物种。</summary>
    public string? Species { get; init; }
}