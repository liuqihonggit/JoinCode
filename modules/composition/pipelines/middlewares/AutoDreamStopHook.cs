namespace JoinCode.Pipelines.Middlewares;

/// <summary>
/// 回合结束钩子 — 把「查询完成」这件事转成一次自动记忆整合的投递（TASK126 / TASK103 §2.3 #40）。
/// <para>
/// 基准是 <c>query/stopHooks.ts:155</c> 的 <c>void executeAutoDream(...)</c>：**fire-and-forget**，
/// 在 stop hook 之前投递、不等待结果。本类照抄这个语义 —— <see cref="OnStopAsync"/> 只投递不等待，
/// 因此 dream 跑多久都不影响回合返回时机。
/// </para>
/// <para>
/// <b>为什么落在 <c>IQueryStopHook</c> 而不是 <c>query-pipeline</c> 的一个中间件节点</b>：
/// dream 消费的是回合结束事件，不需要包裹整个查询。由 <c>StopHookMiddleware</c> 注册完成钩子，
/// 核心查询循环在收尾时触发；profile 管道接线不改变这一层职责。历史取证见 TASK126 §2。
/// </para>
/// <para>
/// <b>为什么返回 Continue 而不是 Stop</b>：管理器遇到 <c>ShouldStop=true</c> 会立即短路返回
/// （<c>QueryStopHookManager.ExecuteStopHooksAsync</c>），那等于本 hook 把「我不阻止停止」
/// 误表达成「到此为止，别问后面的」。返回 Continue 时若无人要求停止，管理器末尾同样返回 Stop，
/// 结果一致但不抢占别的 hook。
/// </para>
/// <para>
/// <b>trigger 为 null 时是「永不放行」而不是「报错」</b>：宿主没加载 Dream 插件（因此没有
/// <c>AutoDreamConfig</c>）或没装 dream 子系统时，正确的行为是不触发，而不是让
/// <c>QueryStopHookManager</c> 构造失败把整个查询链拖下水。
/// </para>
/// <para>
/// <b>为什么收 <c>Func&lt;AutoDreamTrigger?&gt;</c> 而不是实例</b>：插件由 <c>McpInitModule</c>
/// 后台加载，本 hook 却在首次查询构建管道时就被构造 —— 构造期抓依赖实测稳定拿到 null
/// （真机 <c>jcc -p hi</c>：<c>[DREAM-AUTO] hook disabled</c> 与 <c>[CAPS-PLUGIN] dream=load</c> 并存）。
/// 因此解析推迟到每次 <see cref="OnStopAsync"/>，**成功即缓存** ——
/// <see cref="JoinCode.Dream.AutoDreamTrigger"/> 持有扫描节流状态，每回合新建等于废掉节流。
/// </para>
/// <para>
/// 类型一律写全限定名：<c>Core.Query.StopHooks</c> 的 <c>StopHookContext</c>/<c>StopHookResult</c>
/// 与 <c>Core.Hooks.Lifecycle</c> 的同名类型冲突，加 global using 会波及本程序集其它文件
/// （JCC1005 又禁止文件内 using）。
/// </para>
/// </summary>
public sealed class AutoDreamStopHook : Core.Query.StopHooks.IQueryStopHook, Core.Query.StopHooks.IStopHookBackgroundWork, IAsyncDisposable {
    private readonly Func<JoinCode.Dream.AutoDreamTrigger?>? _resolveTrigger;
    private readonly ILogger<AutoDreamStopHook>? _logger;

    private JoinCode.Dream.AutoDreamTrigger? _trigger;
    private int _resolvedOnce;

    /// <summary>在途整合任务 — 排空入口要等它（TASK159）。</summary>
    private Task? _inFlight;

    /// <summary>本 hook 自己的取消源：回合的 ct 不传下去（回合结束即取消，整合会被立刻打断）。</summary>
    private readonly CancellationTokenSource _drainCts = new();

    /// <summary>构造回合结束钩子。</summary>
    /// <param name="resolveTrigger">触发器解析委托；每次停止时调用，返回 null 表示 dream 尚未就绪。</param>
    /// <param name="logger">日志。</param>
    public AutoDreamStopHook(Func<JoinCode.Dream.AutoDreamTrigger?>? resolveTrigger, ILogger<AutoDreamStopHook>? logger = null) {
        _resolveTrigger = resolveTrigger;
        _logger = logger;
    }

    /// <summary>注册名 — 必须与 resources/orders.yaml 的 query_stop_hooks 列表一致。</summary>
    public string Name => nameof(AutoDreamStopHook);

    /// <summary>执行位次 — 由 orders.yaml 的位置派生（列表内越小越先执行），实现类不写数字。</summary>
    public int Priority => OrderIndex.Default.OrderOf("query_stop_hooks", Name);

    /// <inheritdoc />
    public Task<Core.Query.StopHooks.StopHookResult> OnStopAsync(
        Core.Query.StopHooks.StopHookContext context,
        CancellationToken ct = default) {
        var trigger = ResolveTrigger();
        if (trigger is null) {
            return Task.FromResult(Core.Query.StopHooks.StopHookResult.Continue());
        }

        try {
            // 用 _drainCts.Token 而不是 ct：ct 属于本回合，回合返回后就会被取消，
            // 传下去会让整合刚开始就被打断（然后回滚锁、永远整合不成）。
            // 它同时是排空超时的取消源 —— 只有宿主明说要等且等不到时才掐。
            _inFlight = trigger.FireAsync(context.SessionId.Value, _drainCts.Token);
        } catch (Exception ex) {
            // FireAsync 内部已全捕获；这里只兜「投递本身」抛出的极端情况（如线程池拒绝）。
            _logger?.LogWarning(ex, "[AutoDreamStopHook] 自动整合投递失败（忽略，不影响回合）");
        }

        return Task.FromResult(Core.Query.StopHooks.StopHookResult.Continue());
    }

    /// <summary>
    /// 等这次投递的整合结束（TASK159）—— 宿主退出前调用。
    /// <para>
    /// 为什么必须等：<c>-p</c> 回合返回即进程退出，整合刚发起的 HTTP 请求会被直接掐断，
    /// 而它占住的锁还留着「刚占住」的时刻戳。超时后取消让
    /// <see cref="JoinCode.Dream.AutoDreamTrigger"/> 走 catch 分支回滚锁，不留假值。
    /// </para>
    /// </summary>
    /// <param name="timeout">最长等待时长。</param>
    /// <param name="ct">宿主取消令牌。</param>
    public async Task DrainAsync(TimeSpan timeout, CancellationToken ct = default) {
        var pending = Volatile.Read(ref _inFlight);
        if (pending is null || pending.IsCompleted) {
            return;
        }

        if (timeout <= TimeSpan.Zero) {
            _drainCts.Cancel();
            return;
        }

        var finished = await Task.WhenAny(pending, Task.Delay(timeout, ct)).ConfigureAwait(false);
        if (ReferenceEquals(finished, pending)) {
            // 观察异常：FireAsync 自己全捕获，这里只是把「已完成」转成 await 语义，
            // 避免留下未观察的 faulted task 在 Console 退出时被当未处理异常。
            await pending.ConfigureAwait(false);
            return;
        }

        Diag.WriteLine($"[DREAM-AUTO] drain timeout {timeout.TotalSeconds:F0}s — cancel in-flight consolidation（锁会回滚）");
        _drainCts.Cancel();
        try {
            await pending.WaitAsync(FeatureFlagCatalog.GetTimeSpan("AutoDreamStopHook.WaitTimeoutMs")).ConfigureAwait(false);
        } catch (TimeoutException) {
            Diag.WriteLine("[DREAM-AUTO] drain cancel 后仍未收敛（进程即将退出）");
        } catch (OperationCanceledException) {
            // 取消是预期路径：触发器内部已回滚锁。
        }
    }

    /// <summary>
    /// 释放排空取消源 —— 释放前先把在途整合收敛掉（JCC9307：持 Task 字段的类型必须等待它，
    /// 否则资源在任务还在跑的时候就被释放）。正常路径上宿主已经排空过，这里是兜底。
    /// </summary>
    public async ValueTask DisposeAsync() {
        try {
            await DrainAsync(FeatureFlagCatalog.GetTimeSpan("AutoDreamStopHook.DurationMs")).ConfigureAwait(false);
        } catch (Exception ex) {
            // 退出路径上的清理不许再抛 —— 它已经在退出路径上，抛了也没人接。
            Diag.WriteLine($"[DREAM-AUTO] dispose drain failed: {ex.GetType().Name}");
        }

        _drainCts.Dispose();
    }

    /// <summary>解析并缓存触发器；dream 尚未就绪时只在首次打点，避免每回合刷同一行。</summary>
    private JoinCode.Dream.AutoDreamTrigger? ResolveTrigger() {
        var cached = Volatile.Read(ref _trigger);
        if (cached is not null || _resolveTrigger is null) {
            return cached;
        }

        var resolved = _resolveTrigger();
        if (resolved is null) {
            if (Interlocked.Exchange(ref _resolvedOnce, 1) == 0) {
                Diag.WriteLine("[DREAM-AUTO] hook waiting: dream subsystem not registered yet（每回合重试）");
            }

            return null;
        }

        Interlocked.Exchange(ref _trigger, resolved);
        return resolved;
    }
}
