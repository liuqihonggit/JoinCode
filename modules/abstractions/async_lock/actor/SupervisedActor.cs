namespace Core.Utils;

/// <summary>
/// 监督指令 — 子 Actor 失败时父 Actor 的处理决策。
/// </summary>
public enum SupervisorDirective {
    /// <summary>恢复正常,继续运行(失败是暂时的)</summary>
    [EnumValue("resume")] Resume,

    /// <summary>重启子 Actor(Dispose 旧实例 + 创建新实例)</summary>
    [EnumValue("restart")] Restart,

    /// <summary>停止子 Actor,不再重启</summary>
    [EnumValue("stop")] Stop,

    /// <summary>升级给父 Actor 处理(本 Actor 无法处理)</summary>
    [EnumValue("escalate")] Escalate
}

/// <summary>
/// 监督策略 — 决定子 Actor 失败时如何处理。
/// <para>包含最大重启次数、时间窗口、决策函数。</para>
/// <para>预定义:OneForOne(只重启失败的)、AllForOne(重启所有)、Escalate(向上抛)。</para>
/// </summary>
public sealed record SupervisorStrategy(
    int MaxRestarts,
    TimeSpan Within,
    Func<Exception, SupervisorDirective> Decider,
    bool RestartAllSiblings = false,
    ActorBackoffStrategy? Backoff = null) {
    /// <summary>
    /// 默认异常分类 — 对齐 Akka DefaultDecider(DSG033 API对齐)。
    /// <para>OperationCanceledException → Stop(取消是正常终止),其他 → Restart(临时故障)。</para>
    /// </summary>
    public static readonly Func<Exception, SupervisorDirective> DefaultDecider =
        static ex => ex is OperationCanceledException ? SupervisorDirective.Stop : SupervisorDirective.Restart;

    /// <summary>OneForOne — 只重启失败的子 Actor,最多 3 次/分钟</summary>
    public static readonly SupervisorStrategy OneForOne = new(
        3, FeatureFlagCatalog.GetTimeSpan("SupervisedActor.DurationMs"), DefaultDecider, RestartAllSiblings: false);

    /// <summary>AllForOne — 重启所有子 Actor(一个失败影响全部),最多 3 次/分钟</summary>
    public static readonly SupervisorStrategy AllForOne = new(
        3, FeatureFlagCatalog.GetTimeSpan("SupervisedActor.Duration1Ms"), DefaultDecider, RestartAllSiblings: true);

    /// <summary>Escalate — 向上抛给父 Actor 处理</summary>
    public static readonly SupervisorStrategy Escalate = new(
        0, TimeSpan.MaxValue,
        static _ => SupervisorDirective.Escalate,
        RestartAllSiblings: false);
}

/// <summary>
/// 退避策略 — 子 Actor 持续崩溃时指数退避重启(DSG033 S5)。
/// <para>对齐 Akka BackoffSupervisor: MinBackoff → 2×MinBackoff → 4×MinBackoff → ... → MaxBackoff。</para>
/// <para>RandomFactor 抖动防止多个子 Actor 同步重启惊群。</para>
/// </summary>
/// <param name="MinBackoff">最小退避(第 0 次重试)</param>
/// <param name="MaxBackoff">最大退避(延迟上限)</param>
/// <param name="RandomFactor">抖动因子(0=无抖动,0.2=±20%抖动)</param>
public sealed record ActorBackoffStrategy(TimeSpan MinBackoff, TimeSpan MaxBackoff, double RandomFactor = 0.2) {
    /// <summary>
    /// 计算第 n 次重试的退避延迟 — MinBackoff×2^n,上限 MaxBackoff,带 ±RandomFactor 抖动。
    /// </summary>
    /// <param name="restartCount">当前重试次数(0 基)</param>
    /// <returns>退避延迟(>= TimeSpan.Zero)</returns>
    public TimeSpan ComputeDelay(int restartCount) {
        var baseMs = MinBackoff.TotalMilliseconds * Math.Pow(2, restartCount);
        var cappedMs = Math.Min(baseMs, MaxBackoff.TotalMilliseconds);
        var jitter = cappedMs * RandomFactor * (Random.Shared.NextDouble() * 2 - 1);
        return TimeSpan.FromMilliseconds(Math.Max(0, cappedMs + jitter));
    }
}

/// <summary>
/// 子 Actor 状态 — [EnumValue] 由 EnumMetadataGenerator 自动生成映射。
/// </summary>
public enum ChildActorState {
    /// <summary>运行中</summary>
    [EnumValue("running")] Running,

    /// <summary>重启中</summary>
    [EnumValue("restarting")] Restarting,

    /// <summary>已停止</summary>
    [EnumValue("stopped")] Stopped,

    /// <summary>失败(超过最大重启次数)</summary>
    [EnumValue("failed")] Failed
}

/// <summary>
/// 子 Actor 句柄 — 父 Actor 持有,只管理生命周期(启动/停止/重启),不代发消息。
/// <para>消息由外部直接调用子 Actor.SendAsync,保持类型安全。</para>
/// <para>父 Actor 通过 <see cref="SupervisedActor{TCommand}.OnChildFailureAsync"/> 决定如何处理失败。</para>
/// </summary>
public sealed class ChildActorHandle : IAsyncDisposable {
    private readonly Func<CancellationToken, ValueTask<IAsyncDisposable>> _factory;
    private readonly SupervisorStrategy _strategy;
    private readonly Func<ChildActorHandle, Exception, CancellationToken, ValueTask> _onFailure;
    private readonly Func<CancellationToken, ValueTask>? _restartAllSiblings;
    private IAsyncDisposable? _instance;
    private int _restartCount;
    private ImmutableList<DateTimeOffset> _restartTimes = ImmutableList<DateTimeOffset>.Empty;

    /// <summary>子 Actor 唯一标识</summary>
    public string Id { get; }

    /// <summary>当前状态</summary>
    public ChildActorState State { get; private set; } = ChildActorState.Running;

    /// <summary>重启次数</summary>
    public int RestartCount => Volatile.Read(ref _restartCount);

    /// <summary>子 Actor 实例 — 外部可获取强类型引用发消息</summary>
    public IAsyncDisposable? Instance => _instance;

    /// <summary>监督策略</summary>
    public SupervisorStrategy Strategy => _strategy;

    /// <summary>子 Actor 终止回调 — Watch 后父 Actor 设置,子终止时触发(DSG033 S3)；单消费者覆盖语义</summary>
    private Action<ChildActorHandle, TerminationReason>? _terminated;

    /// <summary>设置子 Actor 终止回调 — 传 null 取消；覆盖语义,替代 event += / -=。</summary>
    /// <param name="handler">终止回调；null 表示取消。</param>
    internal void SetTerminatedHandler(Action<ChildActorHandle, TerminationReason>? handler) => _terminated = handler;

    internal ChildActorHandle(
        string id,
        Func<CancellationToken, ValueTask<IAsyncDisposable>> factory,
        SupervisorStrategy strategy,
        Func<ChildActorHandle, Exception, CancellationToken, ValueTask> onFailure,
        Func<CancellationToken, ValueTask>? restartAllSiblings = null) {
        Id = id;
        _factory = factory;
        _strategy = strategy;
        _onFailure = onFailure;
        _restartAllSiblings = restartAllSiblings;
    }

    /// <summary>启动子 Actor</summary>
    internal async ValueTask StartAsync(CancellationToken ct) {
        _instance = await _factory(ct).ConfigureAwait(false);
        State = ChildActorState.Running;
    }

    /// <summary>子 Actor 失败时调用 — 根据策略决定处理方式</summary>
    internal async ValueTask HandleFailureAsync(Exception ex, CancellationToken ct) {
        var directive = _strategy.Decider(ex);
        switch (directive) {
            case SupervisorDirective.Resume:
            State = ChildActorState.Running;
            break;
            case SupervisorDirective.Restart:
            if (_strategy.RestartAllSiblings && _restartAllSiblings is not null) {
                await _restartAllSiblings(ct).ConfigureAwait(false);
            } else {
                await RestartAsync(ct).ConfigureAwait(false);
            }
            break;
            case SupervisorDirective.Stop:
            await StopAsync().ConfigureAwait(false);
            State = ChildActorState.Failed;
            break;
            case SupervisorDirective.Escalate:
            await _onFailure(this, ex, ct).ConfigureAwait(false);
            break;
        }
    }

    /// <summary>
    /// 记录重启时间戳 — 纯函数,不依赖实例状态/时序,供确定性测试。
    /// <para>过滤窗口外旧记录,若窗口内重启次数未超限则添加当前时间戳。</para>
    /// </summary>
    /// <param name="restartTimes">已有重启时间戳列表</param>
    /// <param name="now">当前时间</param>
    /// <param name="within">时间窗口</param>
    /// <param name="maxRestarts">窗口内最大重启次数</param>
    /// <returns>(新列表, 是否成功添加)</returns>
    internal static (ImmutableList<DateTimeOffset> newList, bool added) RecordRestart(
        ImmutableList<DateTimeOffset> restartTimes, DateTimeOffset now, TimeSpan within, int maxRestarts) {
        var filtered = restartTimes.RemoveAll(t => now - t > within);
        if (filtered.Count >= maxRestarts) return (filtered, false);
        return (filtered.Add(now), true);
    }

    private bool TryRecordRestart() {
        var now = DateTimeOffset.UtcNow;
        var added = false;
        ImmutableInterlocked.Update(ref _restartTimes, list => {
            var (newList, wasAdded) = RecordRestart(list, now, _strategy.Within, _strategy.MaxRestarts);
            added = wasAdded;
            return newList;
        });
        if (added) Interlocked.Increment(ref _restartCount);
        return added;
    }

    private async ValueTask RestartAsync(CancellationToken ct) {
        if (!TryRecordRestart()) {
            State = ChildActorState.Failed;
            return;
        }
        State = ChildActorState.Restarting;

        if (_strategy.Backoff is { } backoff) {
            await Task.Delay(backoff.ComputeDelay(Volatile.Read(ref _restartCount)), ct).ConfigureAwait(false);
        }

        if (_instance is not null) {
            try { await _instance.DisposeAsync().ConfigureAwait(false); } catch (Exception ex) { Console.WriteLine($"[ChildActor:{Id}] Dispose 旧实例异常忽略: {ex.Message}"); }
        }

        _instance = await _factory(ct).ConfigureAwait(false);
        State = ChildActorState.Running;
    }

    /// <summary>重启本子 Actor — 供 AllForOne 父 Actor 批量调用(internal)</summary>
    internal ValueTask RestartInternalAsync(CancellationToken ct) => RestartAsync(ct);

    /// <summary>
    /// 只读检查是否允许重启(不实际增加计数) — AllForOne 语义对齐 Akka(DSG033 API对齐)。
    /// <para>Akka: children.All(c => c.RequestRestartPermission(...)) — 所有子都允许才重启全部。</para>
    /// </summary>
    internal bool CanRestart() {
        var now = DateTimeOffset.UtcNow;
        var current = Volatile.Read(ref _restartTimes);
        var filtered = current.RemoveAll(t => now - t > _strategy.Within);
        return filtered.Count < _strategy.MaxRestarts;
    }

    /// <summary>停止子 Actor</summary>
    public async ValueTask StopAsync() {
        if (_instance is not null) {
            try { await _instance.DisposeAsync().ConfigureAwait(false); } catch (Exception ex) { Console.WriteLine($"[ChildActor:{Id}] Stop 异常忽略: {ex.Message}"); }
            _instance = null;
        }
        State = ChildActorState.Stopped;
        _terminated?.Invoke(this, TerminationReason.Stopped);
    }

    /// <summary>释放 — 等同于 StopAsync</summary>
    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}

/// <summary>
/// 监督事件 — 子 Actor 生命周期事件,通过 OutputAsync 流输出。
/// </summary>
public record SupervisorEvent(string ChildId, ChildActorState State, string? Message = null);

/// <summary>子 Actor 终止原因 — DSG033 S3 DeathWatch</summary>
public enum TerminationReason {
    /// <summary>正常停止</summary>
    [EnumValue("stopped")] Stopped,
    /// <summary>失败终止</summary>
    [EnumValue("failed")] Failed,
    /// <summary>Dispose 释放</summary>
    [EnumValue("disposed")] Disposed
}

/// <summary>子 Actor 终止事件 — Watch 后父 Actor 通过 OutputAsync 收到(DSG033 S3)</summary>
public sealed record Terminated(string ChildId, TerminationReason Reason) : SupervisorEvent(ChildId, ChildActorState.Stopped);

/// <summary>
/// 监督 Actor — 继承 ActorBase 获得消息处理 + 输出流,新增树形父子关系 + 监督策略。
/// <para>父 Actor 在 Consumer 线程内管理子 Actor 生命周期,串行无锁。</para>
/// <para>子类必须实现 <see cref="OnChildFailureAsync"/> — 决定子 Actor 失败时如何处理(Rust 风格穷尽处理)。</para>
/// <para>子 Actor 生命周期事件通过 OutputAsync 流输出。</para>
/// </summary>
/// <typeparam name="TCommand">命令类型</typeparam>
public abstract class SupervisedActor<TCommand> : ActorBase<TCommand, SupervisorEvent> {
    private readonly ConcurrentDictionary<string, ChildActorHandle> _children = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _deathPactChildren = new(StringComparer.Ordinal);
    private volatile bool _deathPactPending;

    /// <summary>构造监督 Actor — 无背压(无界通道)</summary>
    protected SupervisedActor() : base() { }

    /// <summary>构造监督 Actor — 有界通道</summary>
    protected SupervisedActor(int? boundedCapacity, BoundedChannelFullMode fullMode = BoundedChannelFullMode.Wait)
        : base(boundedCapacity, fullMode) { }

    /// <summary>构造监督 Actor — 完整背压配置</summary>
    protected SupervisedActor(ActorBackpressure? backpressure) : base(backpressure) { }

    /// <summary>
    /// 子 Actor 失败时如何处理 — 子类必须实现(Rust 风格穷尽处理)。
    /// <para>在父 Actor 的 Consumer 线程内调用,串行无锁。</para>
    /// <para>常见处理:记录日志 + 决定重启/停止/升级 + 通知外部。</para>
    /// </summary>
    /// <param name="child">失败的子 Actor 句柄</param>
    /// <param name="ex">失败异常</param>
    /// <param name="ct">取消令牌</param>
    protected abstract ValueTask OnChildFailureAsync(ChildActorHandle child, Exception ex, CancellationToken ct);

    /// <summary>
    /// 注册并启动子 Actor — 返回句柄,后续可用 handle.Instance 获取强类型引用发消息。
    /// </summary>
    /// <param name="childId">子 Actor 唯一标识</param>
    /// <param name="factory">子 Actor 创建工厂(重启时调用)</param>
    /// <param name="strategy">监督策略</param>
    /// <returns>子 Actor 句柄</returns>
    protected async ValueTask<ChildActorHandle> SpawnChildAsync(
        string childId,
        Func<CancellationToken, ValueTask<IAsyncDisposable>> factory,
        SupervisorStrategy strategy) {
        var handle = new ChildActorHandle(childId, factory, strategy, ReportChildFailureAsync, RestartAllChildrenAsync);
        _children[childId] = handle;
        await handle.StartAsync(CancellationToken.None).ConfigureAwait(false);
        TryPublish(new SupervisorEvent(childId, ChildActorState.Running));
        return handle;
    }

    /// <summary>
    /// 重启所有 Running 状态的子 Actor — AllForOne 策略使用(DSG033 S1)。
    /// <para>已 Stopped/Failed 的子不参与重启。每个子独立计 RestartCount。</para>
    /// </summary>
    protected async ValueTask RestartAllChildrenAsync(CancellationToken ct) {
        var runningChildren = _children.Values.Where(c => c.State == ChildActorState.Running).ToArray();
        if (runningChildren.Length == 0) return;

        if (runningChildren.All(c => c.CanRestart())) {
            foreach (var child in runningChildren) {
                await child.RestartInternalAsync(ct).ConfigureAwait(false);
                TryPublish(new SupervisorEvent(child.Id, ChildActorState.Running, "all-for-one restart"));
            }
        } else {
            foreach (var child in runningChildren) {
                await child.StopAsync().ConfigureAwait(false);
                TryPublish(new SupervisorEvent(child.Id, ChildActorState.Stopped, "all-for-one stop"));
            }
        }
    }

    /// <summary>获取所有子 Actor 句柄</summary>
    protected IReadOnlyList<ChildActorHandle> GetChildren() => _children.Values.ToArray();

    /// <summary>按 ID 获取子 Actor 句柄</summary>
    protected ChildActorHandle? GetChild(string childId) =>
        _children.TryGetValue(childId, out var handle) ? handle : null;

    /// <summary>
    /// 监视子 Actor — 子终止时本 Actor 通过 OutputAsync 收到 Terminated 事件(DSG033 S3)。
    /// <para>对齐 Akka context.watch: 被动感知子 Actor 终止,无需主动轮询。</para>
    /// <para><paramref name="deathPact"/>=true 时启用 DeathPact:子终止后本 Actor 处理下一条命令时抛 <see cref="DeathPactException"/>(Akka 对齐)。</para>
    /// </summary>
    /// <param name="child">被监视的子 Actor</param>
    /// <param name="deathPact">true=子终止后本 Actor 自动失败(DeathPact);false=仅通知不失败</param>
    /// <exception cref="ArgumentNullException">child 为 null</exception>
    protected void Watch(ChildActorHandle child, bool deathPact = false) {
        ArgumentNullException.ThrowIfNull(child);
        child.SetTerminatedHandler(OnChildTerminated);
        if (deathPact) {
            _deathPactChildren.TryAdd(child.Id, 0);
        }
    }

    /// <summary>取消监视子 Actor — 不再接收其 Terminated 事件(DSG033 S3)</summary>
    /// <exception cref="ArgumentNullException">child 为 null</exception>
    protected void Unwatch(ChildActorHandle child) {
        ArgumentNullException.ThrowIfNull(child);
        child.SetTerminatedHandler(null);
        _deathPactChildren.TryRemove(child.Id, out _);
    }

    private void OnChildTerminated(ChildActorHandle child, TerminationReason reason) {
        TryPublish(new Terminated(child.Id, reason));
        if (_deathPactChildren.ContainsKey(child.Id)) {
            _deathPactPending = true;
        }
    }

    /// <summary>DeathPact 检查 — watch(deathPact:true) 的子终止后,处理下一条命令时抛 DeathPactException(Akka 对齐)</summary>
    protected override void OnBeforeProcessCommand() {
        if (_deathPactPending) {
            _deathPactPending = false;
            throw new DeathPactException("watch 的子 Actor 终止,本 Actor 未处理 Terminated,触发 DeathPact");
        }
    }

    /// <summary>停止所有子 Actor — 父 Actor Dispose 时级联</summary>
    protected async ValueTask StopAllChildrenAsync() {
        foreach (var child in _children.Values) {
            await child.StopAsync().ConfigureAwait(false);
            TryPublish(new SupervisorEvent(child.Id, ChildActorState.Stopped));
        }
    }

    /// <summary>子 Actor 失败回调 — 转发给子类实现的 OnChildFailureAsync</summary>
    private async ValueTask ReportChildFailureAsync(ChildActorHandle child, Exception ex, CancellationToken ct) {
        await OnChildFailureAsync(child, ex, ct).ConfigureAwait(false);
        TryPublish(new SupervisorEvent(child.Id, child.State, ex.Message));
    }

    /// <summary>Dispose 时级联停止所有子 Actor</summary>
    public override async ValueTask DisposeAsync() {
        await StopAllChildrenAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// DeathPact 异常 — watch(deathPact:true) 的子 Actor 终止后,父 Actor 未处理 Terminated 时抛出(Akka 对齐)。
/// <para>语义:Actor watch 了子并启用 deathPact,子终止后父处理下一条命令时抛此异常,触发 OnConsumerError。</para>
/// </summary>
public sealed class DeathPactException : Exception {
    /// <summary>初始化 DeathPact 异常</summary>
    public DeathPactException(string message) : base(message) { }
}