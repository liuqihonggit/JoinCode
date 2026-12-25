namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理创建选项
/// </summary>
public sealed record AgentSpawnOptions {
    /// <summary>获取代理描述。</summary>
    public required string Description { get; init; }
    /// <summary>获取代理提示词。</summary>
    public required string Prompt { get; init; }
    /// <summary>获取代理角色。</summary>
    public AgentRole Role { get; init; } = AgentRole.Executor;
    /// <summary>获取执行器变体。</summary>
    public ExecutorVariant? Variant { get; init; }
    /// <summary>获取是否在后台运行。</summary>
    public bool RunInBackground { get; init; }
    /// <summary>获取隔离模式。</summary>
    public AgentIsolationMode IsolationMode { get; init; } = AgentIsolationMode.None;

    /// <summary>
    /// 记忆作用域 — 对齐 TS AgentTool InputSchema 的 memory 参数
    /// null 表示不启用记忆
    /// </summary>
    public AgentMemoryScope? MemoryScope { get; init; }

    /// <summary>
    /// 模型覆盖 — 对齐 TS AgentTool InputSchema 的 model 参数
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// 代理名称 — 对齐 TS AgentTool InputSchema 的 name 参数
    /// 用于 SendMessage 寻址
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// 工作目录覆盖 — 对齐 TS AgentTool InputSchema 的 cwd 参数
    /// </summary>
    public string? Cwd { get; init; }

    /// <summary>
    /// 允许的工具列表 — 对齐 TS PromptCommand.allowedTools
    /// 技能 fork 模式下，限制子智能体只能使用指定工具
    /// 与 AgentDefinition.Tools 合并（调用方优先）
    /// </summary>
    public IEnumerable<string>? AllowedTools { get; init; }

    /// <summary>
    /// 禁止的工具列表 — 与 AgentDefinition.DisallowedTools 合并（调用方优先）
    /// 后台任务由 <c>BackgroundExecutionPolicy.DeniedTools</c> 注入交互类工具
    /// </summary>
    public IEnumerable<string>? DeniedTools { get; init; }

    /// <summary>
    /// 权限模式覆盖 — 后台任务固定为 "unattended"，优先于 AgentDefinition.PermissionMode
    /// </summary>
    public string? PermissionMode { get; init; }

    /// <summary>
    /// 推理努力级别 — 对齐 TS PromptCommand.effort
    /// 技能 fork 模式下，设置子智能体的推理努力级别
    /// </summary>
    public string? Effort { get; init; }

    /// <summary>
    /// Goal 绑定标识 — 该 Agent 服务于哪个 Goal
    /// </summary>
    public GoalId? GoalId { get; init; }

    /// <summary>
    /// Graph 节点绑定标识 — 该 Agent 绑定到 Goal Graph 的哪个节点
    /// </summary>
    public NodeId? GraphNodeId { get; init; }

    /// <summary>
    /// Token 预算 — 限制 Agent 的 Token 消耗
    /// </summary>
    public int? TokenBudget { get; init; }

    /// <summary>
    /// 是否使用全新上下文 — 不继承父 Agent 的 ChatHistory
    /// </summary>
    public bool FreshContext { get; init; }

    /// <summary>
    /// 系统提示词覆盖
    /// </summary>
    public string? SystemPrompt { get; init; }

    /// <summary>
    /// 蜂群运行上下文 — 仅蜂群蜜蜂节点设置（SwarmId/NodeId/边界/变体）；
    /// 用于确定性子代理路径注入边界、只读变体隔离与编译守卫判定。
    /// </summary>
    public SwarmRuntimeContext? SwarmContext { get; init; }

    /// <summary>
    /// 子代理历史对话快照 — 非空时作为子代理初始上下文注入，用于停止/重启后从既有思考记录继续
    /// </summary>
    public IReadOnlyList<ApiMessageDocument>? ConversationSnapshot { get; init; }
}
