namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// Agent 静态描述 — 身份、任务与创建期配置的唯一载体。
/// <para>
/// 这些值创建后不变；从 AgentBase 平铺字段提纯后，构造、快照与展示共享同一语义，
/// 新增描述项只扩展本 record，不再往 AgentBase 上堆字段。
/// </para>
/// </summary>
public sealed record AgentProfile {
    /// <summary>任务描述。</summary>
    public required string Task { get; init; }

    /// <summary>代理名称。</summary>
    public required string Name { get; init; }

    /// <summary>代理角色。</summary>
    public AgentRole Role { get; init; } = AgentRole.Executor;

    /// <summary>执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }

    /// <summary>父代理 ObjectId。</summary>
    public ObjectId? ParentObjectId { get; init; }

    /// <summary>系统提示词。</summary>
    public string? SystemPrompt { get; init; }

    /// <summary>额外指令。</summary>
    public string? Instruction { get; init; }

    /// <summary>Goal 标识。</summary>
    public string? GoalId { get; init; }

    /// <summary>图节点标识。</summary>
    public string? GraphNodeId { get; init; }
}