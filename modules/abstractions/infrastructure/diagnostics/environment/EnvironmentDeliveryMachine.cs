namespace Infrastructure.Diagnostics;

/// <summary>推荐投递状态（DSG074）。</summary>
public enum EnvironmentDeliveryState {
    /// <summary>队列为空。</summary>
    Idle,

    /// <summary>有事件排队，等待任一已配置触发原语命中。</summary>
    Holding,

    /// <summary>触发条件已命中，等待本步 Drain 输出。</summary>
    Ready,
}

/// <summary>推荐投递状态机事件（DSG074）— 除入队/输出外的每个事件对应一个触发原语。</summary>
public enum EnvironmentDeliveryEvent {
    /// <summary>新推荐项入队。</summary>
    Enqueue,

    /// <summary>第 0 轮初始环境捕获（round_zero）。</summary>
    RoundZeroTick,

    /// <summary>每个迭代步（every_step）。</summary>
    StepTick,

    /// <summary>轮次推进（round）。</summary>
    RoundTick,

    /// <summary>检测到新的 commit 事件（every_commit）。</summary>
    CommitTick,

    /// <summary>固定间隔到期（interval）。</summary>
    IntervalTick,

    /// <summary>定时器周期到期（timer）。</summary>
    TimerTick,

    /// <summary>查询收尾且策略 flush_on_end=true。</summary>
    Flush,

    /// <summary>查询收尾且策略 flush_on_end=false（静默丢弃）。</summary>
    Discard,

    /// <summary>输出完成回到空闲。</summary>
    Drain,
}

/// <summary>待投递推荐项（DSG074）— 普通环境事件渲染为提示代码块，0 轮冲突卡直接携带预渲染文本。</summary>
public sealed record EnvironmentDeliveryItem {
    /// <summary>稳定事件 ID（注入去重与压缩标记用）。</summary>
    public string EventId { get; init; } = string.Empty;

    /// <summary>事件类型（git_commit 等，用于触发判定与诊断）。</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>普通环境事件（与 RawText 二选一）。</summary>
    public EnvironmentEvent? Event { get; init; }

    /// <summary>预渲染文本（0 轮冲突引导卡，与 Event 二选一）。</summary>
    public string? RawText { get; init; }

    /// <summary>可选的结构化推荐（DSG078）— 随 RawText 一起投递，供感知会话渲染选项卡。</summary>
    public PerceptionRecommendation? Recommendation { get; init; }
}

/// <summary>推荐投递状态机上下文（DSG074）。</summary>
public sealed class EnvironmentDeliveryContext : FsmContext {
    /// <summary>创建上下文。</summary>
    public EnvironmentDeliveryContext(RuntimeEventDeliveryLevel policy, DateTimeOffset startedAt) {
        Policy = policy;
        LastDeliveredAt = startedAt;
    }

    /// <summary>策略配置。</summary>
    public RuntimeEventDeliveryLevel Policy { get; }

    /// <summary>当前步时刻。</summary>
    public DateTimeOffset Now { get; set; }

    /// <summary>上次实际投递时刻（间隔/定时触发基准）。</summary>
    public DateTimeOffset LastDeliveredAt { get; set; }

    /// <summary>本步是否处于第 0 轮初始环境捕获。</summary>
    public bool RoundZero { get; set; }

    /// <summary>本步是否发生轮次推进。</summary>
    public bool RoundAdvanced { get; set; }

    /// <summary>本步是否发现新的 git commit 事件。</summary>
    public bool CommitArrived { get; set; }

    /// <summary>本次入队的推荐项（动作读取后清空）。</summary>
    public EnvironmentDeliveryItem? Incoming { get; set; }

    /// <summary>待投递队列（FIFO）。</summary>
    public List<EnvironmentDeliveryItem> Pending { get; } = [];

    /// <summary>距上次投递的时长。</summary>
    public TimeSpan Elapsed => Now - LastDeliveredAt;
}

/// <summary>
/// 推荐（AI 提示）投递状态机（DSG074）— 每个 delivery 策略一个实例。
/// <para>状态 Idle→Holding→Ready→Idle；触发原语（round_zero/every_step/round/every_commit/interval/timer）各自是一条带守卫的显式转换，
/// 新增触发方式只需加枚举值 + 一条 [Transition]/[Guard] + 源侧事实，不再修改混合 OR 表达式。</para>
/// </summary>
[FsmStateMachine(typeof(EnvironmentDeliveryState), typeof(EnvironmentDeliveryEvent), EnvironmentDeliveryState.Idle)]
[Transition(EnvironmentDeliveryState.Idle, EnvironmentDeliveryEvent.Enqueue, EnvironmentDeliveryState.Holding)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.Enqueue, EnvironmentDeliveryState.Holding)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.RoundZeroTick, EnvironmentDeliveryState.Ready)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.StepTick, EnvironmentDeliveryState.Ready)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.RoundTick, EnvironmentDeliveryState.Ready)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.CommitTick, EnvironmentDeliveryState.Ready)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.IntervalTick, EnvironmentDeliveryState.Ready)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.TimerTick, EnvironmentDeliveryState.Ready)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.Flush, EnvironmentDeliveryState.Ready)]
[Transition(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.Discard, EnvironmentDeliveryState.Idle)]
[Transition(EnvironmentDeliveryState.Ready, EnvironmentDeliveryEvent.Drain, EnvironmentDeliveryState.Idle)]
public sealed partial class EnvironmentDeliveryMachine {
    private readonly RuntimeEventDeliveryLevel _policy;
    private readonly EnvironmentDeliveryContext _ctx;
    private readonly Fsm<EnvironmentDeliveryState, EnvironmentDeliveryEvent> _fsm;

    /// <summary>按投递策略创建状态机（初始上次投递时刻为 startedAt）。</summary>
    public EnvironmentDeliveryMachine(RuntimeEventDeliveryLevel policy, DateTimeOffset startedAt) {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _ctx = new EnvironmentDeliveryContext(policy, startedAt);
        _fsm = new Fsm<EnvironmentDeliveryState, EnvironmentDeliveryEvent>(_fsmSortedKeys, _fsmRules, EnvironmentDeliveryState.Idle);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
    }

    private void OnFsmStateChanged(object? sender, TransitionResult<EnvironmentDeliveryState, EnvironmentDeliveryEvent> e) =>
        FsmDispatchEvent(e);

    /// <summary>策略名称。</summary>
    public string PolicyName => _policy.Name;

    /// <summary>策略配置。</summary>
    public RuntimeEventDeliveryLevel Policy => _policy;

    /// <summary>当前状态。</summary>
    public EnvironmentDeliveryState State => _fsm.CurrentState;

    /// <summary>排队等待投递的推荐项数。</summary>
    public int PendingCount => _ctx.Pending.Count;

    /// <summary>把一条推荐项加入当前策略的待投递队列。</summary>
    public void Enqueue(EnvironmentDeliveryItem item, DateTimeOffset now) {
        ArgumentNullException.ThrowIfNull(item);
        _ctx.Now = now;
        _ctx.Incoming = item;
        _fsm.Trigger(EnvironmentDeliveryEvent.Enqueue, _ctx);
        _ctx.Incoming = null;
    }

    /// <summary>
    /// 推进一帧：按本步事实触发对应原语；命中守卫后输出全部排队项（FIFO）并回到 Idle。
    /// <para>flush=true 时按策略 FlushOnEnd 选择 Flush（投递）或 Discard（静默丢弃）。</para>
    /// </summary>
    public IReadOnlyList<EnvironmentDeliveryItem> Tick(
        DateTimeOffset now, bool roundAdvanced, bool commitArrived, bool roundZero, bool flush) {
        _ctx.Now = now;
        _ctx.RoundAdvanced = roundAdvanced;
        _ctx.CommitArrived = commitArrived;
        _ctx.RoundZero = roundZero;
        if (flush) {
            _fsm.Trigger(_policy.FlushOnEnd ? EnvironmentDeliveryEvent.Flush : EnvironmentDeliveryEvent.Discard, _ctx);
        } else {
            _fsm.Trigger(EnvironmentDeliveryEvent.RoundZeroTick, _ctx);
            _fsm.Trigger(EnvironmentDeliveryEvent.StepTick, _ctx);
            _fsm.Trigger(EnvironmentDeliveryEvent.RoundTick, _ctx);
            _fsm.Trigger(EnvironmentDeliveryEvent.CommitTick, _ctx);
            _fsm.Trigger(EnvironmentDeliveryEvent.IntervalTick, _ctx);
            _fsm.Trigger(EnvironmentDeliveryEvent.TimerTick, _ctx);
        }
        if (_fsm.CurrentState != EnvironmentDeliveryState.Ready)
            return [];
        var delivered = _ctx.Pending.ToArray();
        _fsm.Trigger(EnvironmentDeliveryEvent.Drain, _ctx);
        return delivered;
    }

    private static EnvironmentDeliveryContext RequireContext(FsmContext? ctx) =>
        ctx as EnvironmentDeliveryContext ?? throw new InvalidOperationException("[RUNTIME-EVENTS] 投递状态机上下文类型不匹配");

    [Guard(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.RoundZeroTick)]
    private static bool GuardRoundZero(FsmContext? ctx) {
        var c = RequireContext(ctx);
        return c.Policy.HasTrigger(RuntimeDeliveryTrigger.RoundZero) && c.RoundZero;
    }

    [Guard(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.StepTick)]
    private static bool GuardEveryStep(FsmContext? ctx) =>
        RequireContext(ctx).Policy.HasTrigger(RuntimeDeliveryTrigger.EveryStep);

    [Guard(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.RoundTick)]
    private static bool GuardRound(FsmContext? ctx) {
        var c = RequireContext(ctx);
        return c.Policy.HasTrigger(RuntimeDeliveryTrigger.Round) && c.RoundAdvanced;
    }

    [Guard(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.CommitTick)]
    private static bool GuardCommit(FsmContext? ctx) {
        var c = RequireContext(ctx);
        return c.Policy.HasTrigger(RuntimeDeliveryTrigger.EveryCommit) && c.CommitArrived;
    }

    [Guard(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.IntervalTick)]
    private static bool GuardInterval(FsmContext? ctx) {
        var c = RequireContext(ctx);
        return c.Policy.HasTrigger(RuntimeDeliveryTrigger.Interval) && c.Elapsed.TotalSeconds >= c.Policy.IntervalSeconds;
    }

    [Guard(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.TimerTick)]
    private static bool GuardTimer(FsmContext? ctx) {
        var c = RequireContext(ctx);
        return c.Policy.HasTrigger(RuntimeDeliveryTrigger.Timer) && c.Elapsed.TotalSeconds >= c.Policy.TimerSeconds;
    }

    [TransitionAction(EnvironmentDeliveryState.Idle, EnvironmentDeliveryEvent.Enqueue)]
    private static void ActEnqueueFromIdle(FsmContext? ctx) => AddPending(ctx);

    [TransitionAction(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.Enqueue)]
    private static void ActEnqueueWhileHolding(FsmContext? ctx) => AddPending(ctx);

    [TransitionAction(EnvironmentDeliveryState.Holding, EnvironmentDeliveryEvent.Discard)]
    private static void ActDiscard(FsmContext? ctx) => RequireContext(ctx).Pending.Clear();

    [TransitionAction(EnvironmentDeliveryState.Ready, EnvironmentDeliveryEvent.Drain)]
    private static void ActDrain(FsmContext? ctx) {
        var c = RequireContext(ctx);
        c.Pending.Clear();
        c.LastDeliveredAt = c.Now;
    }

    private static void AddPending(FsmContext? ctx) {
        var c = RequireContext(ctx);
        if (c.Incoming is not null) c.Pending.Add(c.Incoming);
    }
}
