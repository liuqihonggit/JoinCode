namespace Infrastructure.Diagnostics;

/// <summary>第 0 轮环境捕获生命周期状态（DSG074）。</summary>
public enum EnvironmentRoundZeroState {
    /// <summary>尚未开始（等待首轮收集）。</summary>
    Pending,

    /// <summary>正在探测工具版本与指令文件。</summary>
    Probing,

    /// <summary>已获得事实，正在生成首轮引导推荐。</summary>
    Recommending,

    /// <summary>推荐就绪，等待首轮注入。</summary>
    Ready,

    /// <summary>已在第 0 轮交付（终态）。</summary>
    Delivered,

    /// <summary>探测失败降级（仍会完成第 0 轮，无预检推荐）。</summary>
    Degraded,
}

/// <summary>第 0 轮环境捕获生命周期事件（DSG074）。</summary>
public enum EnvironmentRoundZeroEvent {
    /// <summary>第 0 轮开始。</summary>
    Begin,

    /// <summary>事实采集完成。</summary>
    FactsCaptured,

    /// <summary>事实采集失败/超时降级。</summary>
    CaptureFailed,

    /// <summary>首轮引导推荐已生成。</summary>
    RecommendationsBuilt,

    /// <summary>已交付首轮提示。</summary>
    Delivered,
}

/// <summary>第 0 轮环境捕获状态机上下文（DSG074）。</summary>
public sealed class EnvironmentRoundZeroContext : FsmContext {
    /// <summary>最近一次捕获结果（未采集时为空结果）。</summary>
    public EnvironmentRoundZeroResult Captured { get; set; } = new();

    /// <summary>已生成的推荐项数量（日志/测试观测用）。</summary>
    public int RecommendationCount { get; set; }
}

/// <summary>
/// 第 0 轮环境捕获生命周期状态机（DSG074）— 把「探测环境 → 生成首轮引导推荐 → 交付首轮提示」显式状态化：
/// <para>Pending --Begin--> Probing --FactsCaptured--> Recommending --RecommendationsBuilt--> Ready --Delivered--> Delivered；
/// 探测失败走 Probing --CaptureFailed--> Degraded --Delivered--> Delivered，保证第 0 轮只执行一次且可观测。</para>
/// </summary>
[FsmStateMachine(typeof(EnvironmentRoundZeroState), typeof(EnvironmentRoundZeroEvent), EnvironmentRoundZeroState.Pending)]
[Transition(EnvironmentRoundZeroState.Pending, EnvironmentRoundZeroEvent.Begin, EnvironmentRoundZeroState.Probing)]
[Transition(EnvironmentRoundZeroState.Probing, EnvironmentRoundZeroEvent.FactsCaptured, EnvironmentRoundZeroState.Recommending)]
[Transition(EnvironmentRoundZeroState.Probing, EnvironmentRoundZeroEvent.CaptureFailed, EnvironmentRoundZeroState.Degraded)]
[Transition(EnvironmentRoundZeroState.Recommending, EnvironmentRoundZeroEvent.RecommendationsBuilt, EnvironmentRoundZeroState.Ready)]
[Transition(EnvironmentRoundZeroState.Ready, EnvironmentRoundZeroEvent.Delivered, EnvironmentRoundZeroState.Delivered)]
[Transition(EnvironmentRoundZeroState.Degraded, EnvironmentRoundZeroEvent.Delivered, EnvironmentRoundZeroState.Delivered)]
public sealed partial class EnvironmentRoundZeroMachine {
    private readonly EnvironmentRoundZeroContext _ctx = new();
    private readonly Fsm<EnvironmentRoundZeroState, EnvironmentRoundZeroEvent> _fsm;

    /// <summary>创建第 0 轮环境捕获状态机（初始 Pending）。</summary>
    public EnvironmentRoundZeroMachine() {
        _fsm = new Fsm<EnvironmentRoundZeroState, EnvironmentRoundZeroEvent>(_fsmSortedKeys, _fsmRules, EnvironmentRoundZeroState.Pending);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
    }

    private void OnFsmStateChanged(object? sender, TransitionResult<EnvironmentRoundZeroState, EnvironmentRoundZeroEvent> e) =>
        FsmDispatchEvent(e);

    /// <summary>当前生命周期状态。</summary>
    public EnvironmentRoundZeroState State => _fsm.CurrentState;

    /// <summary>最近一次捕获结果。</summary>
    public EnvironmentRoundZeroResult Captured => _ctx.Captured;

    /// <summary>已生成的推荐项数量。</summary>
    public int RecommendationCount => _ctx.RecommendationCount;

    /// <summary>开始第 0 轮环境探测（仅 Pending 生效）。</summary>
    public void Begin() => _fsm.Trigger(EnvironmentRoundZeroEvent.Begin, _ctx);

    /// <summary>记录探测完成：成功进入 Recommending，失败进入 Degraded。</summary>
    public void CompleteCapture(EnvironmentRoundZeroResult result, bool degraded) {
        _ctx.Captured = result;
        _fsm.Trigger(degraded ? EnvironmentRoundZeroEvent.CaptureFailed : EnvironmentRoundZeroEvent.FactsCaptured, _ctx);
    }

    /// <summary>记录首轮引导推荐已生成并入队（0 项也视为生成完成）。</summary>
    public void SetRecommendations(int count) {
        _ctx.RecommendationCount = count;
        _fsm.Trigger(EnvironmentRoundZeroEvent.RecommendationsBuilt, _ctx);
    }

    /// <summary>标记第 0 轮已完成首轮交付。</summary>
    public void MarkDelivered() => _fsm.Trigger(EnvironmentRoundZeroEvent.Delivered, _ctx);
}
