namespace Infrastructure.Diagnostics;

/// <summary>人工通知门控状态（DSG074）。</summary>
public enum EnvironmentNotifyState {
    /// <summary>可发送通知。</summary>
    Ready,

    /// <summary>冷却中，同类事件重复请求被抑制。</summary>
    Cooldown,
}

/// <summary>人工通知门控事件（DSG074）。</summary>
public enum EnvironmentNotifyEvent {
    /// <summary>发送一次通知（Ready→Cooldown）。</summary>
    Send,

    /// <summary>冷却到期（Cooldown→Ready）。</summary>
    Expire,
}

/// <summary>人工通知门控上下文（DSG074）。</summary>
public sealed class EnvironmentNotifyContext : FsmContext {
    /// <summary>创建上下文。</summary>
    public EnvironmentNotifyContext(DateTimeOffset now, DateTimeOffset? lastSentAt, TimeSpan cooldown) {
        Now = now;
        LastSentAt = lastSentAt;
        Cooldown = cooldown;
    }

    /// <summary>当前时刻。</summary>
    public DateTimeOffset Now { get; }

    /// <summary>该事件键上次通知时刻（无历史为 null）。</summary>
    public DateTimeOffset? LastSentAt { get; set; }

    /// <summary>冷却时长。</summary>
    public TimeSpan Cooldown { get; }

    /// <summary>是否仍处于冷却期。</summary>
    public bool IsCoolingDown => LastSentAt is { } last && Now - last < Cooldown;
}

/// <summary>
/// 人工通知冷却门控状态机（DSG074）— 把「是否已发送/是否仍在冷却期」从 if 表达式变成显式 Ready↔Cooldown 两态。
/// </summary>
[FsmStateMachine(typeof(EnvironmentNotifyState), typeof(EnvironmentNotifyEvent), EnvironmentNotifyState.Ready)]
[Transition(EnvironmentNotifyState.Cooldown, EnvironmentNotifyEvent.Expire, EnvironmentNotifyState.Ready)]
[Transition(EnvironmentNotifyState.Ready, EnvironmentNotifyEvent.Send, EnvironmentNotifyState.Cooldown)]
public sealed partial class EnvironmentNotifyGate {
    private readonly EnvironmentNotifyContext _ctx;
    private readonly Fsm<EnvironmentNotifyState, EnvironmentNotifyEvent> _fsm;

    /// <summary>按持久化历史构造门控；仍在冷却期则停在 Cooldown，否则经 Expire 回到 Ready。</summary>
    public EnvironmentNotifyGate(DateTimeOffset now, DateTimeOffset? lastSentAt, TimeSpan cooldown) {
        _ctx = new EnvironmentNotifyContext(now, lastSentAt, cooldown);
        _fsm = new Fsm<EnvironmentNotifyState, EnvironmentNotifyEvent>(_fsmSortedKeys, _fsmRules, EnvironmentNotifyState.Ready);
        _fsm.SetStateChangedHandler(OnFsmStateChanged);
        if (lastSentAt is not null) {
            _fsm.Trigger(EnvironmentNotifyEvent.Send, _ctx);
            _fsm.Trigger(EnvironmentNotifyEvent.Expire, _ctx);
        }
    }

    /// <summary>当前门控状态。</summary>
    public EnvironmentNotifyState State => _fsm.CurrentState;

    private void OnFsmStateChanged(object? sender, TransitionResult<EnvironmentNotifyState, EnvironmentNotifyEvent> e) =>
        FsmDispatchEvent(e);

    /// <summary>尝试占用发送资格：Ready 时转 Cooldown 并返回 true，冷却中返回 false。</summary>
    public bool TrySend() {
        if (_fsm.CurrentState != EnvironmentNotifyState.Ready)
            return false;
        _ctx.LastSentAt = _ctx.Now;
        return _fsm.Trigger(EnvironmentNotifyEvent.Send, _ctx).Transitioned;
    }

    private static EnvironmentNotifyContext RequireContext(FsmContext? ctx) =>
        ctx as EnvironmentNotifyContext ?? throw new InvalidOperationException("[RUNTIME-NOTIFY] 通知门控上下文类型不匹配");

    [Guard(EnvironmentNotifyState.Cooldown, EnvironmentNotifyEvent.Expire)]
    private static bool GuardCooldownElapsed(FsmContext? ctx) => !RequireContext(ctx).IsCoolingDown;

    [TransitionAction(EnvironmentNotifyState.Ready, EnvironmentNotifyEvent.Send)]
    private static void ActSend(FsmContext? ctx) {
        // LastSentAt 由 TrySend/构造回放维护；动作留空便于将来扩展发送前记录
        _ = RequireContext(ctx);
    }
}
