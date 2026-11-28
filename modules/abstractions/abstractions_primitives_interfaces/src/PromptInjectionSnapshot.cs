namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 每轮注入快照 — 预处理完成后从上下文管理器读取的 System 角色消息拼接
/// （静态前缀 + 动态后缀），以及本轮 LLM 请求 tools 字段的基础工具清单。
/// </summary>
/// <param name="SystemPrompt">本轮实际注入的系统提示词全文。</param>
/// <param name="ToolInventory">本轮请求 tools 字段的工具清单文本（每行 "名称: 摘要"；null = 无工具）。</param>
/// <param name="ToolCount">本轮请求 tools 字段的工具数量。</param>
public sealed record PromptInjectionSnapshot(string SystemPrompt, string? ToolInventory = null, int ToolCount = 0);