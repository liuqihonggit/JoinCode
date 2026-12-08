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
