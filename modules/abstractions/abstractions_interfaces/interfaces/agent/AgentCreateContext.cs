namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// Agent 创建上下文 — 把 16 个平铺构造参数中的身份/任务描述字段收敛为单一对象。
/// <para>运行时依赖（options/queryEngine/logger/clock/contextManager）仍作为构造参数单独传入。</para>
/// <para>放在 Abstractions.Interfaces 层，使 IAgentFactory 契约可直接消费，避免接口层反依赖 llm。</para>
/// </summary>
public sealed record AgentCreateContext {
    /// <summary>任务描述。</summary>
    public required string Task { get; init; }

    /// <summary>显示名称。</summary>
    public string? Name { get; init; }

    /// <summary>代理角色。</summary>
    public AgentRole Role { get; init; } = AgentRole.Executor;

    /// <summary>执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }

    /// <summary>父实体 ID。</summary>
    public ObjectId? ParentObjectId { get; init; }

    /// <summary>系统提示词。</summary>
    public string? SystemPrompt { get; init; }

    /// <summary>附加指令。</summary>
    public string? Instruction { get; init; }

    /// <summary>目标 ID。</summary>
    public string? GoalId { get; init; }

    /// <summary>图节点 ID。</summary>
    public string? GraphNodeId { get; init; }

    /// <summary>会话 ID。</summary>
    public ObjectId SessionId { get; init; }

    /// <summary>自定义唯一 ID。</summary>
    public string? CustomUniqueId { get; init; }
}