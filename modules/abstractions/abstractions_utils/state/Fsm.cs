namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 状态机转换键 — (FromState, Event) 组合键
/// <para>ADR 0040: 禁止用元组，用 readonly record struct 显式命名</para>
/// <para>ADR 0041: 实现 IComparable 支持排序数组 + Array.BinarySearch 查找（替代 FrozenDictionary 哈希桶）</para>
/// </summary>
public readonly record struct TransitionKey<TState, TEvent>(TState From, TEvent Event)
    : IComparable<TransitionKey<TState, TEvent>>
    where TState : struct, Enum
    where TEvent : struct, Enum {
    /// <summary>比较两个转换键的顺序（先按 FromState 再按 Event 排序）。</summary>
    public int CompareTo(TransitionKey<TState, TEvent> other) {
        var fromCmp = Comparer<TState>.Default.Compare(From, other.From);
        return fromCmp != 0 ? fromCmp : Comparer<TEvent>.Default.Compare(Event, other.Event);
    }
}

/// <summary>
/// 守卫委托 — 条件检查，返回 true 才允许转换
/// </summary>
public delegate bool TransitionGuard(FsmContext? ctx);

/// <summary>
/// 动作委托 — 转换时执行的副作用（状态转换后执行）
/// </summary>
public delegate void TransitionAction(FsmContext? ctx);

/// <summary>
/// 状态机共享上下文基类 — 所有状态共享的数据，可选（简单场景不用）
/// <para>用户继承此类定义强类型上下文，AOT 友好</para>
/// <para>熔断标记不放在此处，作为状态枚举的 Faulted 状态值</para>
/// </summary>
public class FsmContext;

/// <summary>
/// 状态机转换规则 — 目标状态 + 守卫 + 动作
/// </summary>
public sealed record TransitionRule<TState>(
    TState Target,
    TransitionGuard? Guard = null,
    TransitionAction? Action = null)
    where TState : struct, Enum;

/// <summary>
/// 转换结果类型
/// </summary>
public enum TransitionOutcome {
    /// <summary>转换成功</summary>
    [EnumValue("transitioned")] Transitioned,

    /// <summary>转换表无此 (FromState, Event) 组合</summary>
    [EnumValue("no_rule")] NoRule,

    /// <summary>守卫检查失败</summary>
    [EnumValue("guard_failed")] GuardFailed,
}

/// <summary>
/// 状态机转换结果
/// </summary>
public sealed record TransitionResult<TState, TEvent>(
    bool Transitioned,
    TState FromState,
    TState ToState,
    TEvent Event,
    TransitionOutcome Outcome)
    where TState : struct, Enum
    where TEvent : struct, Enum;

/// <summary>
/// 企业级状态机 — 转换表 + 守卫 + 共享上下文 + 事件枚举
/// <para>行为流程：获取当前状态 → 查表得到事件函数指针 → 守卫判定 → 执行动作 → 转移</para>
/// <para>ADR 0040: 禁止元组 key，用 TransitionKey record struct；熔断作为状态枚举值</para>
/// <para>ADR 0041: 排序并行数组 + Array.BinarySearch 替代 FrozenDictionary（省内存，连续缓存友好）</para>
/// <para>线程安全：状态用不可变 <see cref="StateCell{TState}"/> 引用 + CAS 原子迁移，读取零阻塞；
/// Action 在状态发布后执行，不占用任何临界区</para>
/// </summary>
public sealed class Fsm<TState, TEvent>
    where TState : struct, Enum
    where TEvent : struct, Enum {
    private readonly TransitionKey<TState, TEvent>[] _sortedKeys;
    private readonly TransitionRule<TState>[] _rules;
    private StateCell<TState> _state;
    private EventHandler<TransitionResult<TState, TEvent>>? _stateChanged;

    /// <summary>当前状态（无锁读取一次性快照）</summary>
    public TState CurrentState => Volatile.Read(ref _state).Value;

    /// <summary>状态变更事件（转换成功后触发）— 兼容旧 event；新代码请使用 <see cref="SubscribeStateChanged"/>。</summary>
    public event EventHandler<TransitionResult<TState, TEvent>>? StateChanged {
        add => _stateChanged += value;
        remove => _stateChanged -= value;
    }

    /// <summary>订阅状态变更 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeStateChanged(EventHandler<TransitionResult<TState, TEvent>> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        _stateChanged += handler;
        return new Unsubscriber(() => _stateChanged -= handler);
    }

    /// <summary>设置状态变更处理器 — 单消费者覆盖语义（ADR 0219）。</summary>
    public void SetStateChangedHandler(EventHandler<TransitionResult<TState, TEvent>>? handler) => _stateChanged = handler;

    /// <summary>
    /// 构造状态机（排序并行数组 — 生成器首选，零构造开销）
    /// </summary>
    /// <param name="sortedKeys">已按 TransitionKey.CompareTo 排序的 key 数组</param>
    /// <param name="rules">与 sortedKeys 并行对应的 rule 数组</param>
    /// <param name="initialState">初始状态</param>
    public Fsm(
        TransitionKey<TState, TEvent>[] sortedKeys,
        TransitionRule<TState>[] rules,
        TState initialState) {
        _sortedKeys = sortedKeys;
        _rules = rules;
        _state = new StateCell<TState>(initialState);
    }

    /// <summary>
    /// 构造状态机（FrozenDictionary 兼容构造 — 内部转排序数组）
    /// </summary>
    public Fsm(
        FrozenDictionary<TransitionKey<TState, TEvent>, TransitionRule<TState>> table,
        TState initialState) {
        var pairs = table.OrderBy(kvp => kvp.Key).ToArray();
        _sortedKeys = pairs.Select(p => p.Key).ToArray();
        _rules = pairs.Select(p => p.Value).ToArray();
        _state = new StateCell<TState>(initialState);
    }

    /// <summary>
    /// 二分查找转换规则 — O(log n)，n 通常 &lt; 15
    /// </summary>
    private TransitionRule<TState>? LookupRule(TransitionKey<TState, TEvent> key) {
        var idx = Array.BinarySearch(_sortedKeys, key);
        return idx >= 0 ? _rules[idx] : null;
    }

    /// <summary>
    /// 触发事件 — 查表 → 守卫判定 → CAS 发布新状态 → 执行动作
    /// <para>线程安全：状态迁移用 CAS 原子完成，CAS 失败说明状态被并发修改，按最新状态重新评估；
    /// Action 与事件在状态发布后执行，不在任何临界区内（并发下守卫可能被多个竞争者分别求值，无副作用）</para>
    /// </summary>
    /// <param name="evt">触发的事件</param>
    /// <param name="ctx">共享上下文（可选）</param>
    /// <returns>转换结果</returns>
    public TransitionResult<TState, TEvent> Trigger(TEvent evt, FsmContext? ctx = null) {
        while (true) {
            var snapshot = Volatile.Read(ref _state);
            var oldState = snapshot.Value;
            var rule = LookupRule(new TransitionKey<TState, TEvent>(oldState, evt));

            if (rule is null)
                return new TransitionResult<TState, TEvent>(false, oldState, oldState, evt, TransitionOutcome.NoRule);

            if (rule.Guard is not null && !rule.Guard(ctx))
                return new TransitionResult<TState, TEvent>(false, oldState, oldState, evt, TransitionOutcome.GuardFailed);

            var next = new StateCell<TState>(rule.Target);
            if (Interlocked.CompareExchange(ref _state, next, snapshot) != snapshot)
                continue;

            rule.Action?.Invoke(ctx);
            var result = new TransitionResult<TState, TEvent>(true, oldState, rule.Target, evt, TransitionOutcome.Transitioned);
            _stateChanged?.Invoke(this, result);
            return result;
        }
    }

    /// <summary>
    /// 尝试触发事件，返回是否转换成功
    /// </summary>
    public bool TryTrigger(TEvent evt, FsmContext? ctx = null)
        => Trigger(evt, ctx).Transitioned;

    /// <summary>
    /// 检查事件是否可触发（查表 + 守卫通过）
    /// </summary>
    public bool CanTrigger(TEvent evt, FsmContext? ctx = null) {
        var state = Volatile.Read(ref _state).Value;
        var rule = LookupRule(new TransitionKey<TState, TEvent>(state, evt));
        if (rule is null)
            return false;

        return rule.Guard is null || rule.Guard(ctx);
    }

    /// <summary>
    /// 获取当前状态下所有可触发的事件（守卫通过的事件）
    /// </summary>
    public IReadOnlyList<TEvent> GetAvailableEvents(FsmContext? ctx = null) {
        var state = Volatile.Read(ref _state).Value;
        var result = new List<TEvent>();
        for (var i = 0; i < _sortedKeys.Length; i++) {
            if (_sortedKeys[i].From.Equals(state)) {
                var rule = _rules[i];
                if (rule.Guard is null || rule.Guard(ctx))
                    result.Add(_sortedKeys[i].Event);
            }
        }
        return result;
    }

    /// <summary>
    /// 强制设置状态（仅用于测试/恢复场景，跳过守卫和动作）
    /// </summary>
    public void ForceSet(TState state) {
        var oldState = Interlocked.Exchange(ref _state, new StateCell<TState>(state)).Value;
        if (!oldState.Equals(state))
            _stateChanged?.Invoke(this, new TransitionResult<TState, TEvent>(true, oldState, state, default, TransitionOutcome.Transitioned));
    }

    /// <summary>
    /// 重置到指定状态（不触发事件）
    /// </summary>
    public void Reset(TState state) => Interlocked.Exchange(ref _state, new StateCell<TState>(state));
}