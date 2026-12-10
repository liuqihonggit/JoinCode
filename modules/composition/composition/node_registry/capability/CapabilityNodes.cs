namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 能力节点清单 — 节点 ID 与 profile 消费点 <c>capabilities</c> 的唯一命名来源。
/// <para>
/// 只登记「真有消费点」的能力：没有消费方的能力是死声明，宁可先不做（vision 就是这种：
/// 当前没有 <c>IVisionService</c> 之类的可选服务被引擎上下文消费，登记它只会造一条假节点）。
/// </para>
/// </summary>
public static class CapabilityNodes {
    /// <summary>能力在 profile 中的消费点 ID（contract: capability）。</summary>
    public const string ConsumerId = "capabilities";

    /// <summary>待办能力节点 ID。</summary>
    public const string Todo = "todo";

    /// <summary>任务能力节点 ID。</summary>
    public const string Task = "task";

    /// <summary>定时任务能力节点 ID。</summary>
    public const string Cron = "cron";

    /// <summary>目标引擎能力节点 ID。</summary>
    public const string Goal = "goal";

    /// <summary>记忆目录能力节点 ID。</summary>
    public const string Memdir = "memdir";

    /// <summary>Dream 后台整理能力节点 ID。</summary>
    public const string Dream = "dream";

    /// <summary>代码索引能力节点 ID。</summary>
    public const string CodeIndex = "code-index";

    /// <summary>全部能力节点 ID（声明顺序无关，仅用于诊断与遍历）。</summary>
    public static IReadOnlyList<string> AllNodeIds { get; } = [Todo, Task, Cron, Goal, Memdir, Dream, CodeIndex];

    /// <summary>全部能力节点实例。</summary>
    public static IReadOnlyList<ICapabilityNode> All { get; } = [
        new TodoCapabilityNode(),
        new TaskCapabilityNode(),
        new CronCapabilityNode(),
        new GoalCapabilityNode(),
        new MemdirCapabilityNode(),
        new DreamCapabilityNode(),
        new CodeIndexCapabilityNode()
    ];

    /// <summary>
    /// 判断某能力在当前 profile 是否启用（语义见 <see cref="ConsumerDeclaration"/>）。
    /// </summary>
    /// <param name="profile">已解析的 profile；<see langword="null"/> 时视为全开。</param>
    /// <param name="capabilityId">能力节点 ID。</param>
    /// <returns>启用返回 <see langword="true"/>。</returns>
    public static bool IsEnabled(ResolvedProfile? profile, string capabilityId) =>
        ConsumerDeclaration.IsEnabled(profile, ConsumerId, capabilityId);
}
