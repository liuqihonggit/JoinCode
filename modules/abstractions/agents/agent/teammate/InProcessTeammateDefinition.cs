namespace Core.Scheduling.Tasks;

/// <summary>
/// 进程内 Teammate 定义 — 描述一个 teammate 的任务、Agent 配置与执行选项。
/// </summary>
public sealed partial class InProcessTeammateDefinition {
    /// <summary>任务唯一标识。</summary>
    public required TaskId TaskId { get; init; }
    /// <summary>teammate 唯一标识。</summary>
    public required TeammateId TeammateId { get; init; }
    /// <summary>任务描述。</summary>
    public required string Task { get; init; }
    /// <summary>系统提示词,可选,覆盖默认 Agent 系统提示。</summary>
    public string? SystemPrompt { get; init; }
    /// <summary>Agent 类型标识,可选。</summary>
    public string? AgentType { get; init; }
    /// <summary>Agent 角色,默认 Executor。</summary>
    public AgentRole Role { get; init; } = AgentRole.Executor;
    /// <summary>执行器变体,可选,用于细分 Agent 执行策略。</summary>
    public ExecutorVariant? Variant { get; init; }
    /// <summary>附加指令,可选,拼接到任务描述后。</summary>
    public string? AdditionalInstructions { get; init; }
    /// <summary>最大迭代次数,默认 50。</summary>
    public int MaxIterations { get; init; } = 50;
    /// <summary>初始上下文列表,可选,在 Agent 启动前注入。</summary>
    public List<string> InitialContext { get; init; } = [];
    /// <summary>团队名称,可选。</summary>
    public string? TeamName { get; init; }
    /// <summary>团队唯一标识,可选。</summary>
    public TeamId? TeamId { get; init; }
    /// <summary>父会话标识,可选,用于关联子会话树。</summary>
    public SessionId? ParentSessionId { get; init; }
    /// <summary>UI 显示颜色,可选。</summary>
    public string? Color { get; init; }
    /// <summary>是否要求 Plan 模式 — 为 true 时自动进入 Plan 模式。</summary>
    public bool PlanModeRequired { get; init; }
    /// <summary>是否连续模式 — 为 true 时后台循环执行,等待消息驱动。</summary>
    public bool ContinuousMode { get; init; }
    /// <summary>隔离模式 — Worktree 时 teammate 在独立工作树中执行（供 mainAgent 接手分析 diff）</summary>
    public AgentIsolationMode IsolationMode { get; init; } = AgentIsolationMode.None;
}
