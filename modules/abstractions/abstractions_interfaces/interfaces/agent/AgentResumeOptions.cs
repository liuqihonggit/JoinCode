namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理恢复选项 - 从已有 transcript 恢复代理执行
/// </summary>
public sealed record AgentResumeOptions {
    /// <summary>获取代理标识。</summary>
    public required AgentId AgentId { get; init; }
    /// <summary>获取新提示词。</summary>
    public required string NewPrompt { get; init; }
    /// <summary>获取会话标识。</summary>
    public SessionId? SessionId { get; init; }
    /// <summary>获取是否在后台运行。</summary>
    public bool RunInBackground { get; init; }
}
