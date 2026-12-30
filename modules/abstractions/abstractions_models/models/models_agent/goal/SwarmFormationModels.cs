namespace JoinCode.Abstractions.Models.Goal;

/// <summary>蜂群边界 — 下发给蜂群与其蜜蜂的写边界（allowed 优先、forbidden 兜底）。</summary>
public sealed class SwarmBoundaries {
    /// <summary>允许写入的路径/通配模式。</summary>
    public List<string> AllowedPaths { get; init; } = [];
    /// <summary>禁止写入的路径/通配模式。</summary>
    public List<string> ForbiddenPaths { get; init; } = [];
    /// <summary>可选的项目/工程标识。</summary>
    public string? Project { get; init; }
    /// <summary>文档访问约束（默认只读）。</summary>
    public string? Docs { get; init; }
}

/// <summary>蜜蜂节点定义 — 由主代理在 <see cref="AtomicTaskSpec.Nodes"/> 中直接给出。</summary>
public sealed class BeeNodeSpec {
    /// <summary>节点 ID（同群唯一，kebab-case）。</summary>
    public string Id { get; init; } = string.Empty;
    /// <summary>节点目标。</summary>
    public string Objective { get; init; } = string.Empty;
    /// <summary>节点验证方式/验收标准。</summary>
    public string Verification { get; init; } = string.Empty;
    /// <summary>依赖的同群节点 ID。</summary>
    public List<string> DependsOn { get; init; } = [];
    /// <summary>可选执行器变体（code/search/explore/verification），省略继承蜂群。</summary>
    public string? Variant { get; init; }
    /// <summary>可选模型覆盖。</summary>
    public string? Model { get; init; }
    /// <summary>可选节点级写边界收窄（写蜂并行时显式给出且互不相交）。</summary>
    public List<string> AllowedPaths { get; init; } = [];
    /// <summary>节点附加约束。</summary>
    public List<string> Constraints { get; init; } = [];
    /// <summary>可选节点对应验收条目（用于未达成项按节点真实归因回抛）。</summary>
    public List<string> AcceptanceItems { get; init; } = [];
}

/// <summary>原子任务规格 — 一个蜂群对应一个原子子任务。</summary>
public sealed class AtomicTaskSpec {
    /// <summary>批次号；同批蜂群 allowed_paths 不得相交。</summary>
    public int Batch { get; init; }
    /// <summary>可独立验收的 scope 条目（非空）。</summary>
    public List<string> ScopeItems { get; init; } = [];
    /// <summary>边界。</summary>
    public SwarmBoundaries Boundaries { get; init; } = new();
    /// <summary>可逐项判定的验收条目（至少 1 条）。</summary>
    public List<string> AcceptanceItems { get; init; } = [];
    /// <summary>显式不做项。</summary>
    public List<string> OutOfScope { get; init; } = [];
    /// <summary>全局约束。</summary>
    public List<string> Constraints { get; init; } = [];
    /// <summary>依赖的前序蜂群/批次声明。</summary>
    public List<string> DependsOn { get; init; } = [];
    /// <summary>蜂群默认模型。</summary>
    public string? Model { get; init; }
    /// <summary>蜂群默认变体，默认 code；节点可覆盖。</summary>
    public string? Variant { get; init; }
    /// <summary>主代理直接给出的 1–6 个蜜蜂节点。</summary>
    public List<BeeNodeSpec> Nodes { get; init; } = [];
}

/// <summary>蜂群生命周期状态。</summary>
public enum SwarmLifecycleState {
    /// <summary>已受理排队。</summary>
    Queued,
    /// <summary>执行中。</summary>
    Running,
    /// <summary>全部节点完成并收口。</summary>
    Completed,
    /// <summary>存在未解决失败或回抛超阈值，未达成。</summary>
    Unmet,
    /// <summary>删除中。</summary>
    Deleting,
    /// <summary>已删除归档。</summary>
    Deleted
}

/// <summary>蜜蜂节点执行状态。</summary>
public enum SwarmBeeState {
    /// <summary>等待依赖就绪。</summary>
    Pending,
    /// <summary>执行中。</summary>
    Running,
    /// <summary>完成。</summary>
    Completed,
    /// <summary>失败。</summary>
    Failed,
    /// <summary>被主代理打断。</summary>
    Interrupted,
    /// <summary>卡死告警（不自动终止）。</summary>
    Stalled,
    /// <summary>被主代理屏蔽。</summary>
    Blocked,
    /// <summary>已由新节点替换（保留记录）。</summary>
    Replaced
}

/// <summary>蜜蜂快照 — 续跑/替换时保留的有限历史，窗口受 SnapshotKeepRounds 裁剪。</summary>
public sealed class SwarmBeeSnapshot {
    /// <summary>尝试序号。</summary>
    public int Attempt { get; set; }
    /// <summary>该次尝试收口状态。</summary>
    public SwarmBeeState Status { get; set; }
    /// <summary>失败/打断原因。</summary>
    public string? Error { get; set; }
    /// <summary>输出摘要。</summary>
    public string? Output { get; set; }
    /// <summary>快照时间。</summary>
    public DateTime At { get; set; }
}

/// <summary>蜂群节点运行记录。</summary>
public sealed class SwarmBeeRecord {
    /// <summary>节点 ID（同群唯一）。</summary>
    public BeeNodeId NodeId { get; set; } = BeeNodeId.Empty;
    /// <summary>节点目标。</summary>
    public string Objective { get; set; } = string.Empty;
    /// <summary>节点验证方式。</summary>
    public string Verification { get; set; } = string.Empty;
    /// <summary>依赖同群节点 ID。</summary>
    public List<string> DependsOn { get; set; } = [];
    /// <summary>解析后的执行器变体（code/search/explore/verification）。</summary>
    public string Variant { get; set; } = "code";
    /// <summary>模型覆盖。</summary>
    public string? Model { get; set; }
    /// <summary>节点写边界（节点级收窄；空表示继承蜂群）。</summary>
    public List<string> AllowedPaths { get; set; } = [];
    /// <summary>节点约束。</summary>
    public List<string> Constraints { get; set; } = [];
    /// <summary>节点对应验收条目（用于真实归因回抛）。</summary>
    public List<string> AcceptanceItems { get; set; } = [];
    /// <summary>执行状态。</summary>
    public SwarmBeeState Status { get; set; } = SwarmBeeState.Pending;
    /// <summary>最近一次执行的子代理 ID。</summary>
    public AgentId? AgentId { get; set; }
    /// <summary>尝试序号（replace 递增）。</summary>
    public int Attempt { get; set; } = 1;
    /// <summary>替换来源节点 ID。</summary>
    public string? ReplacedFrom { get; set; }
    /// <summary>失败/打断/卡死原因。</summary>
    public string? Error { get; set; }
    /// <summary>节点输出摘要。</summary>
    public string? Output { get; set; }
    /// <summary>节点变更文件（审计通过）。</summary>
    public List<string> ChangedFiles { get; set; } = [];
    /// <summary>worktree 路径（写蜂）。</summary>
    public string? WorktreePath { get; set; }
    /// <summary>worktree 分支（写蜂）。</summary>
    public string? WorktreeBranch { get; set; }
    /// <summary>Token 用量。</summary>
    public int TokensUsed { get; set; }
    /// <summary>开始时间。</summary>
    public DateTime? StartedAt { get; set; }
    /// <summary>完成时间。</summary>
    public DateTime? CompletedAt { get; set; }
    /// <summary>续跑快照窗口（仅保留最近 SnapshotKeepRounds 条，不终止执行）。</summary>
    public List<SwarmBeeSnapshot> Snapshots { get; set; } = [];
}

/// <summary>蜂群回抛报告 — 未达成项、out_of_scope 与边界外项的结构化说明。</summary>
public sealed class DeferredScopeReport {
    /// <summary>所属蜂群。</summary>
    public SwarmId SwarmId { get; init; }
    /// <summary>回抛的 scope 条目。</summary>
    public string ScopeItem { get; init; } = string.Empty;
    /// <summary>回抛原因。</summary>
    public string Reason { get; init; } = string.Empty;
    /// <summary>证据。</summary>
    public string? Evidence { get; init; }
    /// <summary>建议后续处理方。</summary>
    public string? SuggestedOwner { get; init; }
    /// <summary>建议边界调整。</summary>
    public string? BoundarySuggestion { get; init; }
    /// <summary>已完成的 scope 条目。</summary>
    public List<string> CompletedScopeItems { get; init; } = [];
    /// <summary>已完成的验收条目。</summary>
    public List<string> CompletedItems { get; init; } = [];
    /// <summary>未达成的验收条目。</summary>
    public List<string> DeferredItems { get; init; } = [];
}

/// <summary>蜂群事件类别常量。</summary>
public static class SwarmEventKinds {
    /// <summary>蜂群完成。</summary>
    public const string SwarmCompleted = "swarm_completed";
    /// <summary>蜂群未达成。</summary>
    public const string SwarmUnmet = "swarm_unmet";
    /// <summary>蜜蜂完成。</summary>
    public const string BeeCompleted = "bee_completed";
    /// <summary>蜜蜂失败。</summary>
    public const string BeeFailed = "bee_failed";
    /// <summary>蜜蜂被打断。</summary>
    public const string BeeInterrupted = "bee_interrupted";
    /// <summary>蜜蜂卡死告警。</summary>
    public const string BeeStalled = "bee_stalled";
    /// <summary>蜂群已删除。</summary>
    public const string SwarmDeleted = "swarm_deleted";
    /// <summary>主代理已回灌编译/测试输出。</summary>
    public const string VerificationDelivered = "verification_delivered";
}

/// <summary>蜂群事件 — 按 (SwarmId, Sequence) 幂等，经 IAgentWaker 合并摘要投递主代理。</summary>
public sealed class SwarmEvent {
    /// <summary>所属蜂群。</summary>
    public SwarmId SwarmId { get; init; }
    /// <summary>蜂群内单调递增序号。</summary>
    public long Sequence { get; init; }
    /// <summary>事件类别（见 <see cref="SwarmEventKinds"/>）。</summary>
    public string Kind { get; init; } = string.Empty;
    /// <summary>批次号。</summary>
    public int? Batch { get; init; }
    /// <summary>节点 ID（节点级事件）。</summary>
    public BeeNodeId? NodeId { get; init; }
    /// <summary>摘要文本。</summary>
    public string Summary { get; init; } = string.Empty;
    /// <summary>回抛报告（终态事件附）。</summary>
    public DeferredScopeReport? Report { get; init; }
}

/// <summary>蜂群提交结果。</summary>
public sealed record SwarmSubmitResult {
    /// <summary>是否受理。</summary>
    public required bool Accepted { get; init; }
    /// <summary>蜂群 ID（受理时非空）。</summary>
    public SwarmId SwarmId { get; init; }
    /// <summary>是否影子模式（只校验规划、不跑蜂）。</summary>
    public bool Shadow { get; init; }
    /// <summary>受理后的生命周期状态。</summary>
    public SwarmLifecycleState State { get; init; }
    /// <summary>人类/模型可读说明。</summary>
    public string Message { get; init; } = string.Empty;
}

/// <summary>蜂群等待结果。</summary>
public sealed record SwarmWaitResult {
    /// <summary>本次返回的事件。</summary>
    public IReadOnlyList<SwarmEvent> Events { get; init; } = [];
    /// <summary>是否仍有未完成蜂群。</summary>
    public bool Pending { get; init; }
}

/// <summary>蜂群运行记录 — 按 SwarmId 独立持久化，不进 GoalState。</summary>
public sealed class SwarmRecord {
    /// <summary>蜂群 ID。</summary>
    public SwarmId SwarmId { get; set; }
    /// <summary>所属会话。</summary>
    public SessionId SessionId { get; set; }
    /// <summary>批次号。</summary>
    public int Batch { get; set; }
    /// <summary>创建时间。</summary>
    public DateTime CreatedAt { get; set; }
    /// <summary>完成/收口时间。</summary>
    public DateTime? CompletedAt { get; set; }
    /// <summary>生命周期状态。</summary>
    public SwarmLifecycleState State { get; set; }
    /// <summary>是否影子模式。</summary>
    public bool Shadow { get; set; }
    /// <summary>任务规格。</summary>
    public AtomicTaskSpec Spec { get; set; } = new();
    /// <summary>节点记录（按创建顺序；replace 后的旧节点保留为 Replaced）。</summary>
    public List<SwarmBeeRecord> Nodes { get; set; } = [];
    /// <summary>事件序号。</summary>
    public long Sequence { get; set; }
    /// <summary>最近事件（供 swarm_wait 消费）。</summary>
    public List<SwarmEvent> Events { get; set; } = [];
    /// <summary>变更文件汇总。</summary>
    public List<string> ChangedFiles { get; set; } = [];
    /// <summary>终态回抛报告。</summary>
    public DeferredScopeReport? Report { get; set; }
    /// <summary>主代理编译/测试输出回灌记录（按时间顺序，供后续验证蜂消费）。</summary>
    public List<SwarmVerificationDelivery> VerificationDeliveries { get; set; } = [];
}

/// <summary>主代理回灌的编译/测试输出 — 闭环蜜蜂 &lt;verification_request&gt;。</summary>
public sealed class SwarmVerificationDelivery {
    /// <summary>所属蜂群。</summary>
    public SwarmId SwarmId { get; init; }
    /// <summary>目标节点 ID（空表示投给所有运行中的验证蜂）。</summary>
    public BeeNodeId? NodeId { get; init; }
    /// <summary>主代理输出的编译/测试文本。</summary>
    public string Output { get; init; } = string.Empty;
    /// <summary>编译/测试是否通过。</summary>
    public bool Success { get; init; }
    /// <summary>主代理执行的命令摘要。</summary>
    public string? Commands { get; init; }
    /// <summary>回灌时间。</summary>
    public DateTime DeliveredAt { get; init; }
}

/// <summary>蜂群能力参数 — 由宿主从 YAML 读取后注入，能力层不读 YAML。</summary>
public sealed class SwarmFormationOptions {
    /// <summary>最大活跃蜂群数。</summary>
    public int MaxActiveSwarms { get; init; } = 8;
    /// <summary>单群最大蜜蜂节点数。</summary>
    public int MaxBeesPerSwarm { get; init; } = 6;
    /// <summary>快照保留轮数。</summary>
    public int SnapshotKeepRounds { get; init; } = 4;
    /// <summary>回抛比例阈值。</summary>
    public double MaxDeferredRatio { get; init; } = 0.5;
    /// <summary>命令邮箱容量。</summary>
    public int CommandChannelCapacity { get; init; } = 64;
    /// <summary>删除宽限毫秒（超时后继续归档，未完成的取消转后台收尾）。</summary>
    public int DeleteGraceMs { get; init; } = 30000;
    /// <summary>影子模式（只校验规划，不跑蜂）。</summary>
    public bool Shadow { get; init; }
    /// <summary>蜂群角色隔离总开关（fail_safe=true）。</summary>
    public bool RoleIsolation { get; init; } = true;
    /// <summary>蜜蜂禁编译开关。</summary>
    public bool BeeBuildDeny { get; init; } = true;
    /// <summary>是否允许模型透传。</summary>
    public bool AllowModelPassthrough { get; init; }
}

/// <summary>蜂群运行上下文 — 随 <c>AgentSpawnOptions</c> 的子代理上下文注入蜜蜂。</summary>
public sealed class SwarmRuntimeContext {
    /// <summary>所属蜂群。</summary>
    public SwarmId SwarmId { get; init; }
    /// <summary>节点 ID。</summary>
    public BeeNodeId NodeId { get; init; } = BeeNodeId.Empty;
    /// <summary>批次号。</summary>
    public int Batch { get; init; }
    /// <summary>执行器变体。</summary>
    public string Variant { get; init; } = "code";
    /// <summary>边界。</summary>
    public SwarmBoundaries Boundaries { get; init; } = new();
    /// <summary>附加约束。</summary>
    public List<string> Constraints { get; init; } = [];
    /// <summary>模型覆盖。</summary>
    public string? Model { get; init; }
    /// <summary>是否只读变体。</summary>
    public bool IsReadOnly => Variant is "search" or "explore" or "verification";
}