namespace Core.Query.StopHooks;

/// <summary>
/// 查询停止 Hook 管理器接口 — 扩展通用 Hook 管理器，负责停止 Hook 的注册与执行
/// </summary>
public interface IQueryStopHookManager : IHookManager {
    /// <summary>
    /// 按优先级依次执行停止 Hook，首个要求停止的结果决定返回值
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="reason">停止原因</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>停止 Hook 执行结果</returns>
    Task<StopHookResult> ExecuteStopHooksAsync(SessionId sessionId, string reason, CancellationToken ct = default);

    /// <summary>
    /// 注册停止 Hook
    /// </summary>
    /// <param name="hook">停止 Hook 实例</param>
    void RegisterStopHook(IQueryStopHook hook);

    /// <summary>
    /// 注销停止 Hook
    /// </summary>
    /// <param name="hookName">Hook 名称</param>
    void UnregisterStopHook(string hookName);
}

/// <summary>
/// 查询停止 Hook 接口 — 单个 Hook 的执行契约
/// </summary>
public interface IQueryStopHook {
    /// <summary>
    /// Hook 名称
    /// </summary>
    string Name { get; }

    /// <summary>
    /// 执行位次 — 数值越小越先执行。值由注册顺序表派生
    /// (<c>OrderIndex.Default.OrderOf("query_stop_hooks", ...)</c>),实现类不得写死数字。
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// 停止回调
    /// </summary>
    /// <param name="context">停止上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>停止 Hook 执行结果</returns>
    Task<StopHookResult> OnStopAsync(StopHookContext context, CancellationToken ct = default);
}

/// <summary>
/// 停止 Hook 投递出去的**后台工作** — 需要一个「进程退出前排空」的入口（TASK159）。
/// <para>
/// 为什么需要它：<see cref="IQueryStopHook"/> 的语义是「别拖慢回合」，所以实现类通常只投递不等待
/// （dream 的自动整合就是这样）。在 Node 里这没问题 —— 有 pending 的 socket/Promise 时 event loop
/// 不会退出，进程会等 HTTP 请求回来。.NET 没有这个性质：前台线程跑完就退出，线程池里的续体直接丢。
/// 于是同一份 fire-and-forget 在 <c>jcc -p</c>（回合返回即退出）里会**掐断正在跑的工作**。
/// </para>
/// <para>
/// 宿主在退出路径上解析本契约并逐个 <see cref="DrainAsync"/>：等一会儿，等不到就取消。
/// 实现类负责在取消时把状态收拾干净（例如回滚占住的锁），不留「看起来像做完」的假值。
/// </para>
/// </summary>
public interface IStopHookBackgroundWork {
    /// <summary>
    /// 等待在途工作结束（带超时）。
    /// </summary>
    /// <param name="timeout">最长等待时长；超时后实现类应取消并收敛状态。</param>
    /// <param name="ct">宿主取消令牌。</param>
    Task DrainAsync(TimeSpan timeout, CancellationToken ct = default);
}

/// <summary>
/// 停止 Hook 上下文
/// </summary>
public sealed partial class StopHookContext {
    /// <summary>
    /// 会话 ID
    /// </summary>
    public required SessionId SessionId { get; init; }

    /// <summary>
    /// 停止原因
    /// </summary>
    public required string Reason { get; init; }

    /// <summary>
    /// 元数据
    /// </summary>
    public Dictionary<string, JsonElement> Metadata { get; init; } = new();
}

/// <summary>停止 Hook 单次执行轨迹。</summary>
/// <param name="Hook">Hook 名称。</param>
/// <param name="Priority">执行位次。</param>
/// <param name="Outcome">结果：continued/stopped/error。</param>
/// <param name="Reason">停止说明/消息/异常类型与消息。</param>
public sealed record StopHookTraceEntry(string Hook, int Priority, string Outcome, string? Reason);

/// <summary>
/// 停止 Hook 执行结果
/// </summary>
public sealed partial class StopHookResult {
    /// <summary>
    /// 是否应停止
    /// </summary>
    public bool ShouldStop { get; init; } = true;

    /// <summary>本次执行的逐 Hook 轨迹（默认 Stop 或首个停止 Hook 之前的全部尝试）。</summary>
    public IReadOnlyList<StopHookTraceEntry> Trace { get; init; } = [];

    /// <summary>
    /// 消息（可选）
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// 阻断错误（对齐 TS stopHooks.ts blockingError）— 仅 hook 主动请求阻断时非空，
    /// 区分"默认 Stop（查询正常完成）"与"hook 请求阻断回灌继续收尾"。
    /// Stop() 不设此字段；Block(message) 设此字段驱动 StopHookMiddleware 回灌。
    /// </summary>
    public string? BlockingError { get; init; }

    /// <summary>
    /// 附加数据
    /// </summary>
    public Dictionary<string, JsonElement> AdditionalData { get; init; } = new();

    /// <summary>
    /// 创建"继续"结果
    /// </summary>
    /// <param name="message">消息（可选）</param>
    /// <returns>ShouldStop=false 的结果</returns>
    public static StopHookResult Continue(string? message = null) => new() { ShouldStop = false, Message = message };

    /// <summary>
    /// 创建"停止"结果
    /// </summary>
    /// <param name="message">消息（可选）</param>
    /// <returns>ShouldStop=true 的结果</returns>
    public static StopHookResult Stop(string? message = null) => new() { ShouldStop = true, Message = message };

    /// <summary>
    /// 创建"阻断"结果（对齐 TS stopHooks.ts blockingError）— hook 主动请求阻断回灌，
    /// 区别于 Stop() 的默认停止语义。BlockingError 非空时 StopHookMiddleware 添加回灌消息。
    /// </summary>
    /// <param name="blockingError">阻断错误说明（回灌到 ChatHistory 供模型收尾）</param>
    /// <returns>ShouldStop=true 且 BlockingError 非空的结果</returns>
    public static StopHookResult Block(string blockingError) => new() { ShouldStop = true, BlockingError = blockingError };
}

/// <summary>
/// 查询停止 Hook 管理器实现 — 按优先级排序执行，首个要求停止的 Hook 决定结果
/// </summary>
public sealed partial class QueryStopHookManager : ServiceEntity, IQueryStopHookManager {
    private ImmutableHamT<string, IQueryStopHook> _hooks = ImmutableHamT<string, IQueryStopHook>.Empty;
    private readonly ILogger<QueryStopHookManager>? _logger;
    private readonly ITelemetryService? _telemetryService;

    /// <summary>
    /// 构造函数 — 注入日志、遥测与**容器里已登记的停止 hook 实现**（均可选）
    /// <para>
    /// TASK126（#40）：<c>IEnumerable&lt;IQueryStopHook&gt;</c> 是这条链唯一的「填入口」。
    /// 在此之前 <c>RegisterStopHook</c> 只有测试在调，<c>resources/orders.yaml</c> 的
    /// <c>query_stop_hooks</c> 恒为空 —— 扩展点齐了、没人往里填，等价于永不触发。
    /// 现在由 DI 收集：实现类只需注册成 <c>IQueryStopHook</c>，顺序由各自的
    /// <see cref="IQueryStopHook.Priority"/>（orders.yaml 派生）决定。
    /// </para>
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="telemetryService">遥测服务</param>
    /// <param name="hooks">容器中登记的停止 hook 实现</param>
    public QueryStopHookManager(
        ILogger<QueryStopHookManager>? logger = null,
        ITelemetryService? telemetryService = null,
        IEnumerable<IQueryStopHook>? hooks = null) {
        _logger = logger;
        _telemetryService = telemetryService;

        if (hooks is null) return;
        foreach (var hook in hooks) {
            RegisterStopHook(hook);
        }
    }

    /// <summary>
    /// 按优先级依次执行停止 Hook，首个要求停止的结果决定返回值
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="reason">停止原因</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>停止 Hook 执行结果</returns>
    public async Task<StopHookResult> ExecuteStopHooksAsync(SessionId sessionId, string reason, CancellationToken ct = default) {
        if (sessionId.IsEmpty) throw new ArgumentException("会话标识不能为空", nameof(sessionId));
        ArgumentNullException.ThrowIfNull(reason);

        var context = new StopHookContext {
            SessionId = sessionId,
            Reason = reason
        };

        var sortedHooks = _hooks.Values.OrderBy(h => h.Priority);
        var trace = new List<StopHookTraceEntry>();

        foreach (var hook in sortedHooks) {
            ct.ThrowIfCancellationRequested();

            try {
                var result = await hook.OnStopAsync(context, ct).ConfigureAwait(false);
                if (result.ShouldStop) {
                    trace.Add(new StopHookTraceEntry(hook.Name, hook.Priority, "stopped", result.BlockingError ?? result.Message));
                    _logger?.LogInformation("[QueryStopHookManager] Hook '{HookName}' requested stop: {Message}", hook.Name, result.Message);
                    RecordStopHookMetrics(hook.Name, true);
                    Diag.WriteLine($"[STOP-HOOK] chain complete hooks={trace.Count} outcome=stopped hook={hook.Name}");
                    return WithTrace(result, trace);
                }
                trace.Add(new StopHookTraceEntry(hook.Name, hook.Priority, "continued", result.Message));
                _logger?.LogDebug("[QueryStopHookManager] Hook '{HookName}' continued: {Message}", hook.Name, result.Message);
            } catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) {
                trace.Add(new StopHookTraceEntry(hook.Name, hook.Priority, "error", $"{ex.GetType().Name}: {ex.Message}"));
                _logger?.LogError(ex, "[QueryStopHookManager] Hook '{HookName}' threw exception", hook.Name);
                RecordStopHookMetrics(hook.Name, false);
            }
        }

        Diag.WriteLine($"[STOP-HOOK] chain complete hooks={trace.Count} outcome=default-stop");
        _logger?.LogDebug("[QueryStopHookManager] Chain finished hooks={HookCount} outcome=default-stop", trace.Count);
        return WithTrace(StopHookResult.Stop(), trace);
    }

    private static StopHookResult WithTrace(StopHookResult result, IReadOnlyList<StopHookTraceEntry> trace) => new() {
        ShouldStop = result.ShouldStop,
        Message = result.Message,
        BlockingError = result.BlockingError,
        AdditionalData = result.AdditionalData,
        Trace = trace.ToArray(),
    };

    /// <summary>
    /// 注册停止 Hook — 同名 Hook 会被覆盖
    /// </summary>
    /// <param name="hook">停止 Hook 实例</param>
    public void RegisterStopHook(IQueryStopHook hook) {
        ArgumentNullException.ThrowIfNull(hook);
        while (true) {
            var current = _hooks;
            var updated = current.SetItem(hook.Name, hook);
            if (Interlocked.CompareExchange(ref _hooks, updated, current) == current) break;
        }
        _logger?.LogDebug("[QueryStopHookManager] Registered stop hook: {HookName} (位次: {Priority})", hook.Name, hook.Priority);
    }

    /// <summary>
    /// 注销停止 Hook
    /// </summary>
    /// <param name="hookName">Hook 名称</param>
    public void UnregisterStopHook(string hookName) {
        ArgumentNullException.ThrowIfNull(hookName);
        while (true) {
            var current = _hooks;
            if (!current.ContainsKey(hookName)) break;
            var updated = current.Remove(hookName);
            if (Interlocked.CompareExchange(ref _hooks, updated, current) == current) break;
        }
        _logger?.LogDebug("[QueryStopHookManager] Unregistered stop hook: {HookName}", hookName);
    }

    private void RecordStopHookMetrics(string hookName, bool isSuccess)
        => _telemetryService?.RecordCount("query.stophook.count", new() { ["hook"] = hookName, ["success"] = isSuccess.ToString() }, "count", "Query stop hook execution count");
}