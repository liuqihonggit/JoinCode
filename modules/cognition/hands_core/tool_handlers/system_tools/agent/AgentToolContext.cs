namespace Tools.Handlers;

/// <summary>
/// Agent 工具中间件共享上下文 — 在管道各阶段间传递状态
/// </summary>
public sealed class AgentToolContext {
    // === 输入 ===

    /// <summary>
    /// 代理描述（3-5 个词）
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// 任务提示词/指令
    /// </summary>
    public required string Prompt { get; init; }

    /// <summary>
    /// 代理类型（可选）
    /// </summary>
    public string? SubagentType { get; init; }

    /// <summary>
    /// 解析后的主类型 — 当 SubagentType 含逗号(如 "worker,researcher")时,取第一个作为实际 spawn 类型
    /// <para>对齐 TS 原版 AgentTypeSpecParser.Parse.PrimaryType</para>
    /// <para>由 AgentValidationMiddleware 解析填充,后续中间件用此值替代原始 SubagentType</para>
    /// </summary>
    public string? ResolvedPrimaryType { get; set; }

    /// <summary>
    /// 允许子代理 spawn 的类型列表 — 当 SubagentType 含逗号时解析出
    /// <para>对齐 TS 原版 allowedAgentTypes: 限制该 agent 只能 spawn 这些类型的子代理</para>
    /// <para>由 AgentValidationMiddleware 解析填充</para>
    /// </summary>
    public IReadOnlyList<string> AllowedAgentTypes { get; set; } = [];

    /// <summary>
    /// 子代理角色，默认为执行器
    /// </summary>
    public AgentRole SubagentRole { get; init; } = AgentRole.Executor;

    /// <summary>
    /// 执行器变体（可选）
    /// </summary>
    public ExecutorVariant? SubagentVariant { get; init; }

    /// <summary>
    /// 模型覆盖: sonnet/opus/haiku（可选）
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// 代理名称，用于 SendMessage 寻址（可选）
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// 是否在后台运行
    /// </summary>
    public bool? RunInBackground { get; init; }

    /// <summary>
    /// 隔离模式: none/worktree（可选）
    /// </summary>
    public string? Isolation { get; init; }

    /// <summary>
    /// 工作目录覆盖（可选）
    /// </summary>
    public string? Cwd { get; init; }

    /// <summary>
    /// 记忆作用域: user/project/local（可选，启用代理记忆）
    /// </summary>
    public string? Memory { get; init; }

    // === AgentValidationMiddleware 填充 ===

    /// <summary>
    /// 验证错误信息 — 由 AgentValidationMiddleware 设置，非 null 表示验证失败
    /// </summary>
    public string? ValidationError { get; set; }

    // === AgentForkMiddleware 填充 ===

    /// <summary>
    /// Fork 结果 — 由 AgentForkMiddleware 设置，非 null 表示走了 fork 路径
    /// </summary>
    public ToolResult? ForkResult { get; set; }

    // === AgentBackgroundSpawnMiddleware 填充 ===

    /// <summary>
    /// 后台 Spawn 结果 — 由 AgentBackgroundSpawnMiddleware 设置，非 null 表示后台模式已启动
    /// </summary>
    public ToolResult? BackgroundSpawnResult { get; set; }

    /// <summary>
    /// Spawn 选项 — 由 AgentBackgroundSpawnMiddleware 设置，供后续中间件使用
    /// </summary>
    public AgentSpawnOptions? SpawnOptions { get; set; }

    // === AgentStreamExecutionMiddleware 填充 ===

    /// <summary>
    /// 代理 ID — 由流式执行中间件设置
    /// </summary>
    public AgentId? AgentId { get; set; }

    /// <summary>
    /// 代理是否成功
    /// </summary>
    public bool Succeeded { get; set; } = true;

    /// <summary>
    /// 错误消息
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// 执行时间（毫秒）
    /// </summary>
    public long? ExecutionTimeMs { get; set; }

    /// <summary>
    /// 子代理 TokenUsage — 由流式执行中间件设置，供 HandoffMiddleware 透传到 ToolResult.Usage
    /// </summary>
    public JoinCode.Abstractions.LLM.Chat.TokenUsage? SubagentUsage { get; set; }

    /// <summary>
    /// 内容输出 — 由流式执行中间件累积
    /// </summary>
    public StringBuilder ContentBuilder { get; } = new();

    /// <summary>
    /// Worktree 路径 — agent 使用 worktree 隔离时设置
    /// 对齐 TS: worktreeInfo.worktreePath
    /// </summary>
    public string? WorktreePath { get; set; }

    /// <summary>
    /// Worktree 分支名 — agent 使用 worktree 隔离时设置
    /// 对齐 TS: worktreeInfo.worktreeBranch
    /// </summary>
    public string? WorktreeBranch { get; set; }

    // === AgentHandoffMiddleware 填充 ===

    /// <summary>
    /// Handoff 安全审查警告 — 由 AgentHandoffMiddleware 设置
    /// </summary>
    public string? HandoffWarning { get; set; }

    // === 最终结果 ===

    /// <summary>
    /// 最终结果 — 由管道末尾设置
    /// </summary>
    public ToolResult? Result { get; set; }
}