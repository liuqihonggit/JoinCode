namespace JoinCode.Adapters;

/// <summary>
/// 后台任务事件泵（M8-8）— 绕开回合作用域的 SubAgentEventChannel，把后台 fork/teammate 生命周期
/// 直推 <see cref="IEventConsumer.OnBackgroundTask"/>（TUI 常驻任务面板事件源）：
/// <para>结构性动机：SubAgentEventChannel 是 AsyncLocal 回合作用域，idle 期到达的后台终态事件被死通道
/// 静默丢弃 — 泵改为进程级订阅 <see cref="IForkSubAgentManager.ForkCompleted"/> 与
/// <see cref="IInProcessTeammateTaskExecutor.TeammateCompleted"/>（两事件源全仓此前零订阅者，现成接入杠杆），
/// 事件到达即推 consumer，与回合边界解耦。</para>
/// <para>两查询面均为可选注入（引擎未注册时对应路径静默跳过，对齐 AgentForkMiddleware 可选依赖形态）；
/// <see cref="Bind"/> 延迟绑定推送出口（消费方实例晚于泵构造 — BridgeServeLoop 内建 consumer 后绑定）。</para>
/// <para>线程安全：事件从 Actor 后台线程到达，consumer 推送安全由实现方自保（BridgeEventConsumer 走
/// TextWriter.Synchronized、InProcessEventConsumer 入队 FIFO），泵侧仅以 volatile 引用交接，不加锁。</para>
/// </summary>
public sealed class BackgroundTaskEventPump : IAsyncDisposable {
    private readonly IForkSubAgentManager? _forkManager;
    private readonly IInProcessTeammateTaskExecutor? _teammateExecutor;
    private readonly ISystemActuatorRegistry? _shellRegistry;
    private readonly IToolTaskHost? _toolTaskHost;
    private readonly ISwarmService? _swarmService;
    private readonly ILogger<BackgroundTaskEventPump>? _logger;
    private readonly IAgentWaker? _waker;
    private readonly ISteerInputMailbox? _mailbox;
    private readonly SessionId? _sessionId;
    private readonly Func<SessionId?>? _sessionProvider;
    private volatile IEventConsumer? _consumer;
    private int _subscribed;

    /// <summary>构造函数 — 注入 fork/teammate 查询与完成事件面（均可选）与可选日志。</summary>
    /// <param name="forkManager">fork 管理器（ForkCompleted 终态事件 + GetActiveForksAsync 快照；null 时 fork 路径静默跳过）</param>
    /// <param name="teammateExecutor">teammate 执行器（TeammateCompleted 终态事件 + GetActiveTeammateSnapshotsAsync 快照；null 时 teammate 路径静默跳过）</param>
    /// <param name="logger">可选日志（快照查询异常降级记录）</param>
    /// <param name="waker">后台事件唤醒器（ADR 0172：用户手动关闭后回灌主代理，可选）</param>
    /// <param name="mailbox">轮内注入邮箱（ADR 0146/0172：运行中的轮次走邮箱，可选）</param>
    /// <param name="sessionId">会话 ID（唤醒按会话寻址；null 时回灌路径整体静默跳过）</param>
    /// <param name="sessionProvider">当前会话 ID 提供者（可选；宿主内会话可换代时优先于 sessionId，防 /clear 后按旧会话寻址）</param>
    /// <param name="shellRegistry">Shell 后台任务注册表（ADR 0177：前台面板直接列出并掐死后台 shell 任务，可选）</param>
    /// <param name="toolTaskHost">托管工具任务宿主（ADR 0173/0177：托管任务与 shell 进程同样要能看能停，可选）</param>
    /// <param name="swarmService">蜂群编排服务（可选；注入后经 <see cref="PublishSwarmSnapshotsAsync"/> 推送蜂群树快照到 TUI）</param>
    public BackgroundTaskEventPump(
        IForkSubAgentManager? forkManager,
        IInProcessTeammateTaskExecutor? teammateExecutor,
        ILogger<BackgroundTaskEventPump>? logger = null,
        IAgentWaker? waker = null,
        ISteerInputMailbox? mailbox = null,
        SessionId? sessionId = null,
        ISystemActuatorRegistry? shellRegistry = null,
        IToolTaskHost? toolTaskHost = null,
        ISwarmService? swarmService = null,
        Func<SessionId?>? sessionProvider = null) {
        _forkManager = forkManager;
        _teammateExecutor = teammateExecutor;
        _logger = logger;
        _waker = waker;
        _mailbox = mailbox;
        _sessionId = sessionId;
        _shellRegistry = shellRegistry;
        _toolTaskHost = toolTaskHost;
        _swarmService = swarmService;
        _sessionProvider = sessionProvider;
    }

    /// <summary>当前会话 ID — 宿主内会话可换代时取提供者实时值，否则取构造注入值。</summary>
    private SessionId? CurrentSessionId => _sessionProvider?.Invoke() ?? _sessionId;

    /// <summary>绑定推送出口（组装层在 consumer 就绪后调用；重绑覆盖 — consumer 全程单实例场景）。</summary>
    /// <param name="consumer">事件消费出口（OnBackgroundTask 四参 upsert）</param>
    public void Bind(IEventConsumer consumer) {
        ArgumentNullException.ThrowIfNull(consumer);
        _consumer = consumer;
    }

    /// <summary>
    /// 向用户上屏一条系统旁白（ADR 0177 — 睡眠恢复时告知"已感知睡眠，任务不会被判超时"）
    /// <para>这是给用户看的状态说明，不进入模型上下文；consumer 未绑定时静默丢弃。</para>
    /// </summary>
    /// <param name="message">旁白文本</param>
    public void PublishSystemNotice(string message) {
        if (string.IsNullOrWhiteSpace(message))
            return;
        _consumer?.OnSystemNotice(message);
    }

    /// <summary>将当前会话的蜂群编队快照批量推送给事件消费方（TUI 蜂群树卡片数据源）。</summary>
    /// <param name="sessionId">会话 ID（null 时回退构造注入的会话 ID）</param>
    /// <param name="ct">取消令牌</param>
    public async Task PublishSwarmSnapshotsAsync(SessionId? sessionId = null, CancellationToken ct = default) {
        if (_swarmService is null || !JccFeatureFlags.SwarmFormationTuiSnapshotEnabled || _consumer is not { } consumer) return;
        var targetSession = sessionId ?? CurrentSessionId;
        try {
            var records = await _swarmService.ListAsync(targetSession, ct).ConfigureAwait(false);
            foreach (var record in records) {
                var depthByNode = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var bee in record.Nodes) {
                    depthByNode[bee.NodeId.Value] = ComputeSwarmNodeDepth(bee.NodeId, record.Nodes);
                }

                var lastActivityByNode = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var evt in record.Events) {
                    if (evt.NodeId is { IsEmpty: false } && !string.IsNullOrWhiteSpace(evt.Summary)) {
                        lastActivityByNode[evt.NodeId.GetValueOrDefault().Value] = evt.Summary;
                    }
                }

                var nodes = new List<SwarmNodeSummary>(record.Nodes.Count);
                foreach (var bee in record.Nodes) {
                    lastActivityByNode.TryGetValue(bee.NodeId.Value, out var lastActivity);
                    nodes.Add(new SwarmNodeSummary(
                        NodeId: bee.NodeId,
                        Role: string.IsNullOrWhiteSpace(bee.Variant) ? "bee" : bee.Variant,
                        Goal: bee.Objective,
                        State: bee.Status.ToString().ToLowerInvariant(),
                        Depth: depthByNode.TryGetValue(bee.NodeId.Value, out var d) ? d : 0,
                        DependsOn: bee.DependsOn.Count > 0 ? [.. bee.DependsOn] : null,
                        LastActivity: lastActivity,
                        IsError: bee.Status is SwarmBeeState.Failed or SwarmBeeState.Interrupted));
                }

                var end = record.CompletedAt ?? DateTime.UtcNow;
                var elapsedMs = (int)Math.Clamp((end - record.CreatedAt).TotalMilliseconds, 0, int.MaxValue);
                var formation = record.Spec is { Batch: > 0 } spec ? $"batch-{spec.Batch}" : "dag";
                consumer.OnSwarmUpdated(record.SwarmId, formation, nodes, elapsedMs);
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogDebug(ex, "[BackgroundTaskEventPump] 推送蜂群快照失败");
        }
    }

    private static int ComputeSwarmNodeDepth(BeeNodeId nodeId, List<SwarmBeeRecord> bees) {
        var map = new Dictionary<string, SwarmBeeRecord>(StringComparer.Ordinal);
        foreach (var b in bees) map[b.NodeId.Value] = b;
        var depth = 0;
        var current = nodeId.Value;
        var visited = new HashSet<string>(StringComparer.Ordinal) { nodeId.Value };
        while (map.TryGetValue(current, out var bee) && bee.DependsOn.Count > 0) {
            var parent = bee.DependsOn[0];
            if (!visited.Add(parent)) break;
            depth++;
            current = parent;
        }
        return Math.Min(depth, 4);
    }

    /// <summary>订阅两完成事件面（幂等 — 重复调用零副作用；无异步等待，订阅即生效）。</summary>
    public Task StartAsync() {
        if (Interlocked.Exchange(ref _subscribed, 1) != 0)
            return Task.CompletedTask;
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件装配层：后台任务泵与进程同生命周期，事件源随宿主释放  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
        if (_forkManager is not null)
            _forkManager.ForkCompleted += OnForkCompleted;
        if (_teammateExecutor is not null)
            _teammateExecutor.TeammateCompleted += OnTeammateCompleted;
#pragma warning restore JCC9313
        return Task.CompletedTask;
    }

    /// <summary>全量快照 upsert（回合结束边界调用）— fork/teammate/shell/托管任务后追加蜂群树快照；fork 按快照实际 State 推（running 补发 + 终态幂等重发，
    /// 避免把 TUI 已定格的终态条目拉回 running 的倒退）并透传 ForkSubAgent.TaskDescription（Identity 同源，
    /// 空/空白仍传空串 — TUI 侧空 description 回退显示 taskId）；teammate 快照为活跃集合，全发 running。
    /// 单查询面异常降级日志不中断（Actor 可能已释放，监控路径不得杀回合收尾）。</summary>
    /// <param name="ct">取消令牌</param>
    public async Task PublishSnapshotAsync(CancellationToken ct = default) {
        var consumer = _consumer;
        if (consumer is null)
            return;

        await PublishForkSnapshotAsync(consumer, ct).ConfigureAwait(false);
        await PublishTeammateSnapshotAsync(consumer, ct).ConfigureAwait(false);
        await PublishShellSnapshotAsync(consumer, ct).ConfigureAwait(false);
        await PublishToolTaskSnapshotAsync(consumer, ct).ConfigureAwait(false);
        await PublishSwarmSnapshotsAsync(ct: ct).ConfigureAwait(false);
    }

    private async Task PublishForkSnapshotAsync(IEventConsumer consumer, CancellationToken ct) {
        if (_forkManager is null)
            return;
        try {
            var forks = await _forkManager.GetActiveForksAsync(ct).ConfigureAwait(false);
            foreach (var fork in forks) {
                consumer.OnBackgroundTask(BackgroundTaskKinds.Fork, TaskId.From(fork.ForkId.Value),
                    NormalizeForkDescription(fork.TaskDescription), MapForkState(fork.State));
                if (MapForkState(fork.State) == BackgroundTaskStates.Running)
                    consumer.OnTaskStarted(TaskId.From(fork.ForkId.Value), NormalizeForkDescription(fork.TaskDescription), taskType: "fork");
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "后台任务泵 fork 快照查询失败，跳过本批");
        }
    }

    private async Task PublishTeammateSnapshotAsync(IEventConsumer consumer, CancellationToken ct) {
        if (_teammateExecutor is null)
            return;
        try {
            var teammates = await _teammateExecutor.GetActiveTeammateSnapshotsAsync(ct).ConfigureAwait(false);
            foreach (var teammate in teammates) {
                consumer.OnBackgroundTask(BackgroundTaskKinds.Teammate, TaskId.From(teammate.TeammateId.Value), teammate.Task ?? string.Empty, BackgroundTaskStates.Running);
                consumer.OnTaskStarted(TaskId.From(teammate.TeammateId.Value), teammate.Task ?? string.Empty, taskType: "teammate");
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "后台任务泵 teammate 快照查询失败，跳过本批");
        }
    }

    private async Task PublishShellSnapshotAsync(IEventConsumer consumer, CancellationToken ct) {
        // ADR 0177: Shell 后台任务也必须出现在同一面板 —— 否则用户在前台根本看不见、也掐不死
        if (_shellRegistry is null)
            return;
        try {
            var shells = await _shellRegistry.ListTasksAsync(ct).ConfigureAwait(false);
            foreach (var shell in shells.Where(s => s.Status == TaskExecutionStatus.Running)) {
                consumer.OnBackgroundTask(BackgroundTaskKinds.Shell, shell.TaskId, shell.Command, BackgroundTaskStates.Running,
                    ShellDetail(shell));
                consumer.OnTaskStarted(shell.TaskId, shell.Command, taskType: "shell");
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "后台任务泵 shell 快照查询失败，跳过本批");
        }
    }

    private async Task PublishToolTaskSnapshotAsync(IEventConsumer consumer, CancellationToken ct) {
        // ADR 0173/0177: 托管工具任务补齐同一面板 —— 面板原先只有 fork/teammate/shell，
        // 而这批任务恰恰是"模型调了个长跑工具、结果还没回来"的那一类，看不见就只能靠模型自己想起来。
        if (_toolTaskHost is null)
            return;
        await Task.CompletedTask.ConfigureAwait(false);
        try {
            var tasks = _toolTaskHost.List(CurrentSessionId)
                .Where(task => task.Status == ToolTaskStatus.Running);
            foreach (var task in tasks) {
                var label = $"{task.ToolName}（托管）";
                consumer.OnBackgroundTask(BackgroundTaskKinds.Tool, task.TaskId, label, BackgroundTaskStates.Running,
                    BackgroundEventTexts.TaskRuntime(task.Elapsed, task.Suspended));
                consumer.OnTaskStarted(task.TaskId, label, taskType: BackgroundTaskKinds.Tool);
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "后台任务泵托管工具任务快照查询失败，跳过本批");
        }
    }

    /// <summary>
    /// shell 后台任务的耗时说明 — 只有注册表拿到活跃口径时才说（ADR 0177）
    /// <para>零值 = 该任务没登记进 <c>SessionToolMap</c>（例如注册表未接活跃时钟）。这时候宁可不说，
    /// 也不要用墙钟差值算一个"已运行 3 小时"——那正是睡眠唤醒后最误导人的数字。</para>
    /// </summary>
    /// <param name="shell">shell 后台任务信息</param>
    /// <returns>格式化详情；无活跃口径时为 null</returns>
    private static string? ShellDetail(SystemActuatorBackgroundTaskInfo shell) =>
        shell.ActiveElapsed > TimeSpan.Zero
            ? BackgroundEventTexts.TaskRuntime(shell.ActiveElapsed, shell.Suspended)
            : null;

    /// <summary>停止后台任务（M8-8 后续 — 基准 BackgroundTasksDialog.tsx:268-289 x 停止）：
    /// kind 分派 — fork → <see cref="IForkSubAgentManager.CancelForkAsync"/>、teammate →
    /// <see cref="IInProcessTeammateTaskExecutor.StopTeammateAsync"/>、shell →
    /// <see cref="ISystemActuatorRegistry.CancelTaskAsync"/>（Stop 档：取消生命周期并清理资源；
    /// Interrupt 只断当前 work 不杀生命周期、Terminate 走消息收尾 — 两档语义不同不适用）。
    /// <para>ADR 0177：只有引擎真的接受停止才发 cancelled 终态并回灌主代理。调用失败一律当"没停成"，
    /// 面板保留 running、主代理不会收到"用户已取消"的假消息（旧实现在 catch 里把 dispatched 置 true，
    /// 停止失败也宣告成功）。</para>
    /// kind 对应查询面未注册（引擎无该能力）或未知 kind → 零分派零推送（面板不可能存在对应条目）。</summary>
    /// <param name="kind">任务类别（BackgroundTaskKinds.Fork / Teammate / Shell）</param>
    /// <param name="taskId">任务标识（forkId / teammateId / shell 后台任务 ID）</param>
    /// <param name="ct">取消令牌</param>
    public async Task StopTaskAsync(string kind, TaskId taskId, CancellationToken ct = default) {
        var dispatched = false;
        try {
            if (kind == BackgroundTaskKinds.Fork && _forkManager is { } forkManager) {
                await forkManager.CancelForkAsync(ForkId.From(taskId.Value), ct).ConfigureAwait(false);
                dispatched = true;
            } else if (kind == BackgroundTaskKinds.Teammate && _teammateExecutor is { } teammateExecutor) {
                await teammateExecutor.StopTeammateAsync(TeammateId.From(taskId.Value), ct).ConfigureAwait(false);
                dispatched = true;
            } else if (kind == BackgroundTaskKinds.Shell && _shellRegistry is { } shellRegistry) {
                dispatched = await shellRegistry.CancelTaskAsync(taskId, ct).ConfigureAwait(false);
            } else if (kind == BackgroundTaskKinds.Tool && _toolTaskHost is { } toolTaskHost) {
                // 托管任务没有"取消已终态也无所谓"的语义：只有仍在跑的才受理，已结束的不能被说成"已停止"
                dispatched = toolTaskHost.TryGet(taskId)?.Status == ToolTaskStatus.Running && toolTaskHost.TryCancel(taskId);
            }
        } catch (Exception ex) {
            // 引擎停止调用失败 = 没停成：不发终态、不谎报"用户已取消"
            _logger?.LogWarning(ex, "后台任务泵停止 {Kind} {TaskId} 引擎调用失败，保留 running 状态", kind, taskId);
        }

        if (!dispatched)
            return;

        _consumer?.OnBackgroundTask(kind, taskId, string.Empty, BackgroundTaskStates.Cancelled);

        // ADR 0172 §2：用户关闭 = 一次主代理可感知的取消。面板收到终态之后，主代理也必须知道
        // 这个任务不会再出结果，否则它会继续等一个已经不存在的任务（悬空等待）。
        BackgroundEventMetrics.RecordUserCancelled();
        await NotifyUserCancelledAsync(kind, taskId).ConfigureAwait(false);
    }

    /// <summary>
    /// 回灌"用户取消了后台任务"给主代理 — 空闲开会话轮 / 运行中进注入邮箱 / 无唤醒目标回退邮箱
    /// </summary>
    /// <param name="kind">任务类别</param>
    /// <param name="taskId">任务标识</param>
    private async Task NotifyUserCancelledAsync(string kind, TaskId taskId) {
        if (CurrentSessionId is not { } sessionId || sessionId.IsEmpty)
            return;

        var text = BackgroundEventTexts.UserCancelled(kind, taskId);

        if (_waker is null) {
            _mailbox?.Enqueue(sessionId, text);
            return;
        }

        try {
            var outcome = await _waker.WakeAsync(sessionId, WakeReason.BackgroundTaskCancelled, text).ConfigureAwait(false);
            if (outcome is WakeOutcome.StartedTurn or WakeOutcome.Throttled)
                return;
            // RunningNoop / NoTarget / Rejected：轮内已由邮箱承担，回退投递是唯一保底
            _mailbox?.Enqueue(sessionId, text);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "后台任务取消回灌失败: {Kind} {TaskId}", kind, taskId);
        }
    }

    /// <summary>退订两完成事件面（幂等 — 未订阅/重复退订零副作用；无超时无等待，退订即完成）。</summary>
    public Task StopAsync() {
        if (Interlocked.Exchange(ref _subscribed, 0) != 0) {
            if (_forkManager is not null)
                _forkManager.ForkCompleted -= OnForkCompleted;
            if (_teammateExecutor is not null)
                _teammateExecutor.TeammateCompleted -= OnTeammateCompleted;
        }
        return Task.CompletedTask;
    }

    /// <summary>释放 — 等价 StopAsync 退订（无资源需异步清理）。</summary>
    public ValueTask DisposeAsync() => new(StopAsync());

    /// <summary>ForkCompleted → OnBackgroundTask("fork", forkId, taskDescription, 终态)。
    /// Bind 前到达的事件丢弃（组装顺序保证泵先 Bind 后 Start，仅测试直接触发可能越过）。
    /// TASK073 Phase 3 — 同时触发 OnTaskNotification（NDJSON 专用，更详细的事件字段）。</summary>
    private void OnForkCompleted(object? sender, ForkCompletedEventArgs e) {
        _consumer?.OnBackgroundTask(BackgroundTaskKinds.Fork, TaskId.From(e.ForkId.Value), e.TaskDescription, MapForkState(e.State));
        var status = MapForkState(e.State) switch {
            BackgroundTaskStates.Completed => "completed",
            BackgroundTaskStates.Failed => "failed",
            BackgroundTaskStates.Cancelled => "stopped",
            _ => "failed"
        };
        _consumer?.OnTaskNotification(TaskId.From(e.ForkId.Value), status, e.TaskDescription ?? string.Empty);
    }

    /// <summary>TeammateCompleted → OnBackgroundTask("teammate", teammateId, task, 终态)。
    /// 事件参数只有 IsSuccess 二态 — 被终止/失败统一映射 failed（无 cancelled 信号源，见泵 XML 注释）。
    /// TASK073 Phase 3 — 同时触发 OnTaskNotification（NDJSON 专用，更详细的事件字段）。</summary>
    private void OnTeammateCompleted(object? sender, TeammateCompletedEventArgs e) {
        var state = e.IsSuccess ? BackgroundTaskStates.Completed : BackgroundTaskStates.Failed;
        _consumer?.OnBackgroundTask(BackgroundTaskKinds.Teammate, TaskId.From(e.TeammateId.Value), e.Task, state);
        _consumer?.OnTaskNotification(TaskId.From(e.TeammateId.Value), e.IsSuccess ? "completed" : "failed", e.Task ?? string.Empty);
    }

    /// <summary>ForkState → 协议四值：[EnumValue] 唯一数据源取值，merged 折叠 completed
    /// （合并即成功终态 — MergeFork 不发完成事件，快照路径亦过滤 merged，此处仅防御性折叠）。</summary>
    private static string MapForkState(ForkState state) =>
        state.ToValue() == "merged" ? BackgroundTaskStates.Completed : state.ToValue();

    /// <summary>快照描述归一化 — 非空白透传（与终态事件路径 TaskDescription 同源），空/空白回退空串
    /// （对齐既有 fallback 形态，TUI 侧空 description 显示 taskId）。</summary>
    private static string NormalizeForkDescription(string? taskDescription) =>
        string.IsNullOrWhiteSpace(taskDescription) ? string.Empty : taskDescription;
}

/// <summary>后台任务种类（M8-8 — 协议 kind 字段值；有限集合字符串常量，后续枚举化随面板扩展收编）。</summary>
public static class BackgroundTaskKinds {
    /// <summary>后台 fork 子代理（AgentForkMiddleware 回退路径 — 继承父上下文分叉）。</summary>
    public const string Fork = "fork";

    /// <summary>后台 teammate 子代理（AgentForkMiddleware 优先路径 — ContinuousMode 消息驱动）。</summary>
    public const string Teammate = "teammate";

    /// <summary>后台 shell 命令（ShellBackgroundMiddleware 转后台的进程 — 面板可直接掐死，ADR 0177）。</summary>
    public const string Shell = "shell";

    /// <summary>托管工具任务（ADR 0173 P5b — 前台面板同样要能看见并取消）。</summary>
    public const string Tool = "tool";
}

/// <summary>后台任务状态（M8-8 — 协议 state 字段值；与 native_tui 侧约定四值）。</summary>
public static class BackgroundTaskStates {
    /// <summary>运行中。</summary>
    public const string Running = "running";

    /// <summary>成功终态。</summary>
    public const string Completed = "completed";

    /// <summary>失败终态。</summary>
    public const string Failed = "failed";

    /// <summary>取消终态。</summary>
    public const string Cancelled = "cancelled";
}
