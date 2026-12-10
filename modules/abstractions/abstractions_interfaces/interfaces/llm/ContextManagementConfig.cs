namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// API 端上下文管理配置 — 对齐 TS apiMicrocompact.ts ContextManagementConfig
/// 通过 context_management 请求参数告诉 Anthropic API 在服务端自动清理工具结果
/// </summary>
public sealed class ContextManagementConfig {
    /// <summary>
    /// 上下文编辑策略列表
    /// </summary>
    public required IReadOnlyList<ContextEditStrategy> Edits { get; init; }
}
