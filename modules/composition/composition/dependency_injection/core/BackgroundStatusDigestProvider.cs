namespace Core.DependencyInjection;

/// <summary>
/// 后台现状投影实现 — 每轮"后台有什么"的紧凑摘要与闸门 6 句柄校验（ADR 0198 / DSG058）。
/// <para>
/// 数据面与 <c>shell_background_list</c> 同一口径（四类运行中句柄）：
/// shell 后台注册表 / 前台进程生命周期表 / 托管工具任务 / 后台子代理。
/// 摘要按"等待目标"分组：同一目标的多路等待只占一行，句柄退到行内 ——
/// 否则两个同命令的等候在提示里会退化成"同一条事实的两份拷贝"，只能靠时长猜。
/// 所有依赖均可选：未装配的宿主对应来源静默跳过（单元测试与独立宿主保持旧行为）。
/// </para>
/// </summary>
public sealed partial class BackgroundStatusDigestProvider : IBackgroundStatusDigest {
    /// <summary>摘要最多列出的目标组数 — 注入面是"现状提醒"不是审计视图，超出部分折叠。</summary>
    internal static readonly int MaxEntries = FeatureFlagCatalog.GetInt("BackgroundStatusDigestProvider.MaxEntries"); // yaml默认 5

    /// <summary>编译队列条目的分组键前缀 — 唯一真相，构造与识别都必须走它（两处字面量漂移会让尾行分叉失效）。</summary>
    internal const string BuildGroupKeyPrefix = "build:";

    /// <summary>同一目标最多列出的句柄数 — 重复发起不该把一行写成句柄墙，其余折叠成计数。</summary>
    internal static readonly int MaxHandlesPerGroup = FeatureFlagCatalog.GetInt("BackgroundStatusDigestProvider.MaxHandlesPerGroup"); // yaml默认 4

    /// <summary>单条命令/描述的截断长度 — 一行一条，避免长命令撑爆摘要。</summary>
    internal static readonly int MaxCommandChars = FeatureFlagCatalog.GetInt("BackgroundStatusDigestProvider.MaxCommandChars"); // yaml默认 40

    // 预算参数（TASK366 / TASK367）— 统一经 ToolTaskBudgetConfig 校验：非法值回退默认并登记错误提示 AI。
    private static readonly TimeSpan DefaultToolBudget = ToolTaskBudgetConfig.DefaultToolBudget;
    private static readonly TimeSpan ShellBudget = ToolTaskBudgetConfig.ShellBudget;
    private static readonly TimeSpan ProcessBudget = ToolTaskBudgetConfig.ProcessBudget;
    private static readonly TimeSpan AgentBudget = ToolTaskBudgetConfig.AgentBudget;
    private static readonly TimeSpan BuildBudget = ToolTaskBudgetConfig.BuildBudget;
    private static readonly int BudgetWarnPercent = ToolTaskBudgetConfig.WarnPercent;

    /// <summary>
    /// 同目标多路的决策提示（DSG058 §3.4）— 摘要的用途是让模型**做决策**，不是替它做决策。
    /// <para>
    /// 纯等待是"观测"不是"执行"：同一目标两路的结果完全相同，所以关掉一路、用较晚发起的一路顶替旧的、
    /// 或两路都留（各自用途/冗余）都成立；提示只给依据与动作入口，选哪条由模型判断。
    /// </para>
    /// </summary>
    internal const string DuplicateDecisionHint =
        "同目标多路＝重复观测（结果相同），由你取舍：关掉多余（tool_task_cancel / shell_background_cancel 按句柄类型）、用较晚发起的一路顶替旧的（先取消再等）、或都留（各有用途/冗余）。";

    private readonly ISystemActuatorRegistry? _shellRegistry;
    private readonly SessionToolMap? _toolMap;
    private readonly IToolTaskHost? _toolTaskHost;
    private readonly IAgentLifecycleManager? _agents;
    private readonly IBuildQueueService? _buildQueue;
    private readonly ILogger<BackgroundStatusDigestProvider>? _logger;
    private readonly ToolTaskBudgetLedger _budgetLedger;
    private readonly ConcurrentDictionary<string, ProcessBudgetObservation> _processObservations = new(StringComparer.Ordinal);

    /// <summary>构造函数 — 所有来源可选，缺省表示该宿主未装配对应能力。</summary>
    /// <param name="shellRegistry">shell 后台任务注册表（可选）。</param>
    /// <param name="toolMap">会话工具生命周期表（可选）。</param>
    /// <param name="toolTaskHost">托管工具任务宿主（可选）。</param>
    /// <param name="agents">子代理生命周期管理器（可选）。</param>
    /// <param name="buildQueue">编译队列（可选 — 编译是第五类在跑的东西，DSG059）。</param>
    /// <param name="logger">日志记录器（可选）。</param>
    /// <param name="budgetLedger">预算账本（可选 — 缺省纯内存，不触盘；宿主装配传入持久化实例）。</param>
    public BackgroundStatusDigestProvider(
        ISystemActuatorRegistry? shellRegistry = null,
        SessionToolMap? toolMap = null,
        IToolTaskHost? toolTaskHost = null,
        IAgentLifecycleManager? agents = null,
        IBuildQueueService? buildQueue = null,
        ILogger<BackgroundStatusDigestProvider>? logger = null,
        ToolTaskBudgetLedger? budgetLedger = null) {
        _shellRegistry = shellRegistry;
        _toolMap = toolMap;
        _toolTaskHost = toolTaskHost;
        _agents = agents;
        _buildQueue = buildQueue;
        _logger = logger;
        _budgetLedger = budgetLedger ?? ToolTaskBudgetLedger.InMemory(ToolTaskBudgetConfig.OverrunMemory);

        // 启动诊断：投影开关必须有据可查（AGENTS.md §3.2-10）；构造发生在容器装配期，只打一次。
        Diag.WriteLine($"[BG-PROJECTION] waitTarget={JccFeatureFlags.BackgroundWaitTargetEnabled} notifyCompact={JccFeatureFlags.NotifyCompactionEnabled} singleEntry={JccFeatureFlags.BuildSingleEntryEnabled} budget={JccFeatureFlags.ToolTaskBudgetEnabled} budgetNotice={JccFeatureFlags.ToolTaskBudgetNoticeEnabled} warnPercent={BudgetWarnPercent} ledger={(budgetLedger is null ? "memory" : "injected")}");
    }

    /// <inheritdoc />
    public async Task<string?> BuildDigestAsync(CancellationToken cancellationToken = default) {
        try {
            var configErrors = TimeParameterGuard.GetErrors();
            if (JccFeatureFlags.ToolTaskBudgetEnabled) {
                try {
                    await RecordCompletedAsync(cancellationToken).ConfigureAwait(false);
                } catch (Exception ex) when (ex is not OperationCanceledException) {
                    // 记账失败不得拖垮摘要：本轮跳过记账，下一轮再补（同句柄幂等）
                    _logger?.LogWarning(ex, "[BackgroundStatusDigest] 预算记账失败，本轮忽略");
                }
            }

            var entries = await CollectEntriesAsync(cancellationToken).ConfigureAwait(false);
            if (entries.Count == 0 && configErrors.Count == 0)
                return null;
            if (entries.Count == 0)
                return BuildConfigErrorDigest(configErrors);

            // 开关只关一半等于没开关：关闭 BackgroundWaitTarget 时摘要必须逐条回到旧渲染，
            // 否则 A/B 对比与回滚只有闸门那一半生效。
            return JccFeatureFlags.BackgroundWaitTargetEnabled
                ? BuildGroupedDigest(entries, configErrors)
                : BuildLegacyDigest(entries, configErrors);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // 摘要只是提醒，构建失败不得影响回合（ADR 0198 失败降级）
            _logger?.LogWarning(ex, "[BackgroundStatusDigest] 摘要构建失败，本轮跳过注入");
            return null;
        }
    }

    /// <summary>按目标分组的现状投影 — 一个目标一行，句柄退到行内（DSG058 默认口径）。</summary>
    private static string BuildGroupedDigest(List<DigestEntry> entries, IReadOnlyList<string> configErrors) {
        var groups = GroupEntries(entries);
        var shared = groups.Where(g => g.Count > 1).ToList();
        var duplicateExtra = shared.Sum(g => g.Count - 1);

        // 编译任务的身份在编译队列（build_queue_status / build_output），shell_background_list 看不到它；
        // 尾行必须按"本轮有没有编译"分叉，否则提示把模型指向查不到东西的工具，白烧一个回合。
        var hasBuild = entries.Any(e => e.GroupKey.StartsWith(BuildGroupKeyPrefix, StringComparison.Ordinal));

        var builder = new StringBuilder();
        builder.AppendLine(IBackgroundStatusDigest.MessageOpenTag);
        builder.AppendLine(BuildGroupedHeader(entries.Count, shared, duplicateExtra, hasBuild));
        AppendConfigErrors(builder, configErrors);
        foreach (var group in groups.Take(MaxEntries))
            builder.AppendLine(FormatGroup(group));
        if (groups.Count > MaxEntries)
            builder.AppendLine($"…其余 {groups.Count - MaxEntries} 组省略");
        builder.AppendLine(hasBuild
            ? "等待完成选 round_gate=6 等候后台；编译任务用 build_queue_status / build_output，其它用 shell_background_output。"
            : "等待完成选 round_gate=6 等候后台；短期阻塞用 shell_background_output。");
        if (duplicateExtra > 0)
            builder.AppendLine(DuplicateDecisionHint);
        builder.Append("</background-status>");
        return builder.ToString();
    }

    /// <summary>
    /// 分组口径的首行 — 提示的读法是"一个目标 + 多次观测"，所以必须直接说清有几路在等同一件事。
    /// 旧文案"其中 N 路与其它路同目标"（N = 路数减组数）在两路同目标时会说成"1 路"，正好把"多个"说少。
    /// </summary>
    private static string BuildGroupedHeader(int total, List<List<DigestEntry>> shared, int duplicateExtra, bool hasBuild) {
        // 首行是模型最先扫到的"去哪看"，编译在跑时 shell_background_list 里查不到它 —— 入口必须跟着来源换。
        var targets = hasBuild ? "shell_background_list / build_queue_status" : "shell_background_list / tool_task_list";
        if (shared.Count == 0)
            return $"后台还有 {total} 项在跑（查看：{targets}）";

        // 只有一组重复时把"几路在等同一目标"说全（最常见的形态就是两路同命令）
        var detail = shared.Count == 1
            ? $"其中 {shared[0].Count} 路在等同一目标"
            : $"其中 {shared.Count} 个目标各有多路等待，共 {duplicateExtra} 路重复";
        return $"后台还有 {total} 项在跑（{detail}；查看：{targets}）";
    }

    /// <summary>开关关闭时的旧渲染 — 逐条句柄 + 命令前缀，保持与改造前逐字一致（回滚腿）。</summary>
    private static string BuildLegacyDigest(List<DigestEntry> entries, IReadOnlyList<string> configErrors) {
        var builder = new StringBuilder();
        builder.AppendLine(IBackgroundStatusDigest.MessageOpenTag);
        builder.AppendLine($"后台还有 {entries.Count} 项在跑（查看：shell_background_list / tool_task_list）");
        AppendConfigErrors(builder, configErrors);
        foreach (var entry in entries.Take(MaxEntries))
            builder.AppendLine($"- [{entry.Display}] {TruncatePrefix(entry.RawLabel)}（{entry.TimeLabel} {FormatDuration(entry.Elapsed)}）{BudgetSuffix(entry)}");
        if (entries.Count > MaxEntries)
            builder.AppendLine($"…其余 {entries.Count - MaxEntries} 项省略");
        builder.AppendLine("等待完成选 round_gate=6 等候后台；短期阻塞用 shell_background_output。");
        builder.Append("</background-status>");
        return builder.ToString();
    }

    /// <summary>参数非法回退提示（TASK367）— 即使当前零句柄也要注入，避免错配的参数让防护静默失效。</summary>
    private static string BuildConfigErrorDigest(IReadOnlyList<string> configErrors) {
        var builder = new StringBuilder();
        builder.AppendLine(IBackgroundStatusDigest.MessageOpenTag);
        AppendConfigErrors(builder, configErrors);
        builder.Append("</background-status>");
        return builder.ToString();
    }

    private static void AppendConfigErrors(StringBuilder builder, IReadOnlyList<string> configErrors) {
        foreach (var error in configErrors)
            builder.AppendLine($"⚠ 参数配置错误（已回退默认值，防护仍生效）：{error}");
    }

    /// <inheritdoc />
    public async Task<bool> HasRunningHandleAsync(CancellationToken cancellationToken = default) {
        try {
            return (await CollectEntriesAsync(cancellationToken).ConfigureAwait(false)).Count > 0;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // 探测失败按"有句柄"放行：误拒闸门 6 比空等一次更伤主路径
            _logger?.LogWarning(ex, "[BackgroundStatusDigest] 句柄探测失败，按放行处理");
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<AwaitHandleCheck> CheckAwaitHandlesAsync(
        string? evidence, string? note, CancellationToken cancellationToken = default) {
        try {
            var entries = await CollectEntriesAsync(cancellationToken).ConfigureAwait(false);
            var running = BuildRunningHandles(entries);
            var text = $"{evidence} {note}";

            // 第一层：运行句柄原文命中。shell 后台的 TaskId 是裸 base36（如 bll9azupt），
            // 没有可猜的前缀 —— 只要 evidence 里原样抄了句柄就算点名成功；正则只能覆盖有前缀的形态。
            var matched = entries
                .Where(e => !string.IsNullOrWhiteSpace(e.Token)
                            && text.Contains(e.Token, StringComparison.OrdinalIgnoreCase))
                .Select(e => new RunningHandle(
                    e.Token, e.Subject, FormatDuration(e.Elapsed), GroupSize(entries, e.GroupKey)))
                .ToList();

            // 第二层：强形态句柄（tooltask-* / local_bash_* / PID n）—— 只用于发现"点名了但不在运行"。
            // 裸 token 不参与这一层：把普通英文词误判成句柄会让闸门 fail-closed 卡死主路径。
            var tokens = ExtractHandleTokens(text);
            var unmatched = tokens
                .Where(t => !entries.Any(e => e.Token.Equals(t, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (matched.Count == 0 && unmatched.Count == 0)
                return new AwaitHandleCheck(entries.Count > 0, [], [], running);

            return new AwaitHandleCheck(entries.Count > 0, matched, unmatched, running);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // 校验失败按"无未命中"放行：闸门只是防呆，不能因探测异常卡死主路径
            _logger?.LogWarning(ex, "[BackgroundStatusDigest] 句柄校验失败，按放行处理");
            return new AwaitHandleCheck(true, [], [], []);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>?> GetRunningHandlesAsync(CancellationToken cancellationToken = default) {
        try {
            var entries = await CollectEntriesAsync(cancellationToken).ConfigureAwait(false);
            return new HashSet<string>(entries.Select(e => e.Token), StringComparer.OrdinalIgnoreCase);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // null = 未知，通知压实必须据此 fail-open（不丢弃任何断言）
            _logger?.LogWarning(ex, "[BackgroundStatusDigest] 运行句柄集合探测失败，通知压实按未知处理");
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<BackgroundPerceptionSnapshot> CollectPerceptionAsync(CancellationToken cancellationToken = default) {
        // 先对账再收集：死进程从 map 摘除后不会再出现在运行中句柄里。
        var grace = TimeSpan.FromMilliseconds(FeatureFlagCatalog.GetInt("PerceptionSession.DeadReapGraceMs"));
        var reaped = _toolMap?.ReapDeadProcesses(grace) ?? [];
        var entries = await CollectEntriesAsync(cancellationToken).ConfigureAwait(false);
        var running = BuildRunningHandles(entries);
        var lost = reaped
            .Select(info => new BackgroundLostHandle(
                $"PID {info.ProcessId}",
                string.IsNullOrWhiteSpace(info.Subject) ? info.ToolName.Value : info.Subject,
                string.IsNullOrWhiteSpace(info.Command) ? info.ToolName.Value : info.Command))
            .ToList();
        return new BackgroundPerceptionSnapshot(running, lost);
    }

    /// <summary>收集四类运行中句柄 — registry 与进程表按 BackgroundTaskId 去重。</summary>
    private async Task<List<DigestEntry>> CollectEntriesAsync(CancellationToken cancellationToken) {
        var entries = new List<DigestEntry>();
        var shellTaskIds = new HashSet<string>(StringComparer.Ordinal);
        var seq = 0;
        seq = await CollectShellTaskEntriesAsync(entries, shellTaskIds, seq, cancellationToken).ConfigureAwait(false);
        seq = CollectToolProcessEntries(entries, shellTaskIds, seq);
        seq = CollectBuildQueueEntries(entries, seq);
        seq = CollectToolTaskEntries(entries, seq);
        seq = await CollectAgentEntriesAsync(entries, seq, cancellationToken).ConfigureAwait(false);
        return entries;
    }

    private async Task<int> CollectShellTaskEntriesAsync(
        List<DigestEntry> entries, HashSet<string> shellTaskIds, int seq, CancellationToken cancellationToken) {
        if (_shellRegistry is null) return seq;
        var tasks = await _shellRegistry.ListTasksAsync(cancellationToken).ConfigureAwait(false);
        var (budget, calibratedFrom) = ResolveBudget(ToolTaskBudgetLedger.CategoryShell, ShellBudget);
        foreach (var task in tasks.Where(t => t.Status is TaskExecutionStatus.Pending or TaskExecutionStatus.Running).OrderBy(t => t.CreatedAt)) {
            shellTaskIds.Add(task.TaskId.Value);
            var (subject, waitKey) = WaitTarget.FromCommand(task.Command);
            entries.Add(new DigestEntry(KeyOrFallback(waitKey, $"shell:{task.TaskId}"), subject, task.TaskId.Value,
                task.Command, task.TaskId.Value, "活跃", task.ActiveElapsed, ToOffset(task.CreatedAt), seq++) {
                InspectHint = "shell_background_list / shell_background_output",
                Category = ToolTaskBudgetLedger.CategoryShell,
                Budget = budget,
                BudgetCalibratedFrom = calibratedFrom,
            });
        }
        return seq;
    }

    private int CollectToolProcessEntries(List<DigestEntry> entries, HashSet<string> shellTaskIds, int seq) {
        if (_toolMap is null) return seq;
        var (budget, calibratedFrom) = ResolveBudget(ToolTaskBudgetLedger.CategoryProcess, ProcessBudget);
        foreach (var info in _toolMap.GetAll().Values.OrderBy(i => i.StartTime)) {
            if (info.BackgroundTaskId is { IsEmpty: false } taskId && shellTaskIds.Contains(taskId.Value)) continue;
            if (JccFeatureFlags.BuildSingleEntryEnabled && BuildCommandDetector.IsBuildCommand(info.Command)) continue;
            entries.Add(new DigestEntry(KeyOrFallback(info.WaitKey, $"process:{info.ProcessId}"),
                string.IsNullOrWhiteSpace(info.Subject) ? WaitTarget.TruncateTail(info.ToolName.Value) : info.Subject,
                $"PID {info.ProcessId}", info.ToolName.Value, info.ProcessId.ToString(), "活跃",
                _toolMap.ActiveElapsed(info), ToOffset(info.StartTime), seq++) {
                Category = ToolTaskBudgetLedger.CategoryProcess,
                Budget = budget,
                BudgetCalibratedFrom = calibratedFrom,
            });
        }
        return seq;
    }

    private int CollectBuildQueueEntries(List<DigestEntry> entries, int seq) {
        if (_buildQueue is null) return seq;
        var (budget, calibratedFrom) = ResolveBudget(ToolTaskBudgetLedger.CategoryBuild, BuildBudget);
        foreach (var build in _buildQueue.GetStatus().RecentBuilds
            .Where(b => b.Status is BuildQueueEntryStatus.Building or BuildQueueEntryStatus.Queued)
            .OrderBy(b => b.Request.SubmittedAt)) {
            var building = build.Status == BuildQueueEntryStatus.Building;
            var elapsed = building && build.StartedAt is { } started
                ? TimeSpan.FromSeconds(Math.Max(0, (DateTimeOffset.UtcNow - started).TotalSeconds)) : TimeSpan.Zero;
            entries.Add(new DigestEntry($"{BuildGroupKeyPrefix}{build.Request.WorkingDirectory}|{build.Request.Command}",
                BuildSubject(build.Request.Command), build.BuildId.Value, build.Request.Command, build.BuildId.Value,
                building ? "活跃" : "排队", elapsed, ToOffset(build.StartedAt), seq++) {
                InspectHint = "build_queue_status / build_output",
                Category = ToolTaskBudgetLedger.CategoryBuild,
                Budget = budget,
                BudgetCalibratedFrom = calibratedFrom,
            });
        }
        return seq;
    }

    private int CollectToolTaskEntries(List<DigestEntry> entries, int seq) {
        if (_toolTaskHost is null) return seq;
        var (budget, calibratedFrom) = ResolveBudget(ToolTaskBudgetLedger.CategoryToolTask, DefaultToolBudget);
        foreach (var task in _toolTaskHost.List().Where(t => t.Status == ToolTaskStatus.Running).OrderBy(t => t.StartedAt)) {
            // 托管重试信息（DSG066）：行内提示「正在自动重试第 N 次 + 上次瞬态失败」，避免模型误判卡死而取消/重发。
            var retryNote = task.LastRetryError is { Length: > 0 } retryError
                ? $"重试中第{task.Attempt}次，上次 {WaitTarget.TruncateTail(retryError)}"
                : null;
            entries.Add(new DigestEntry(KeyOrFallback(task.WaitKey, $"task:{task.TaskId}"),
                string.IsNullOrWhiteSpace(task.Subject) ? task.ToolName : task.Subject,
                task.TaskId.Value, task.ToolName, task.TaskId.Value, "活跃", task.Elapsed, ToOffset(task.StartedAt), seq++, retryNote) {
                InspectHint = "tool_task_list / tool_task_output",
                Category = ToolTaskBudgetLedger.CategoryToolTask,
                Budget = budget,
                BudgetCalibratedFrom = calibratedFrom,
            });
        }
        return seq;
    }

    private async Task<int> CollectAgentEntriesAsync(List<DigestEntry> entries, int seq, CancellationToken cancellationToken) {
        if (_agents is null) return seq;
        var running = await _agents.GetRunningAgentsAsync(cancellationToken).ConfigureAwait(false);
        var (budget, calibratedFrom) = ResolveBudget(ToolTaskBudgetLedger.CategoryAgent, AgentBudget);
        foreach (var agent in running.OrderBy(a => a.StartedAt ?? DateTime.MinValue)) {
            var elapsed = agent.StartedAt is { } started
                ? TimeSpan.FromSeconds(Math.Max(0, (DateTime.UtcNow - started).TotalSeconds)) : TimeSpan.Zero;
            entries.Add(new DigestEntry($"agent:{agent.Id}", WaitTarget.TruncateTail(agent.Description),
                agent.Id, agent.Description ?? string.Empty, agent.Id, "子代理，已跑",
                elapsed, ToOffset(agent.StartedAt), seq++) {
                InspectHint = "agent_list / agent_status",
                Category = ToolTaskBudgetLedger.CategoryAgent,
                Budget = budget,
                BudgetCalibratedFrom = calibratedFrom,
            });
        }
        return seq;
    }

    /// <summary>一类句柄的有效预算 — 上次超预算在有效期内时按上次实际耗时抬高（TASK367）。</summary>
    private (TimeSpan Budget, TimeSpan? CalibratedFrom) ResolveBudget(string category, TimeSpan configured) {
        if (!JccFeatureFlags.ToolTaskBudgetEnabled || configured <= TimeSpan.Zero
            || !_budgetLedger.TryGetLastOverrun(category, out var last))
            return (configured, null);

        var actual = TimeSpan.FromMilliseconds(last.ActualMs);
        if (actual <= configured)
            return (configured, null);

        // 向上取整到整秒：展示口径按秒截断，不取整会让校准后的预算看起来仍"贴着线"。
        var roundedMs = Math.Ceiling(actual.TotalMilliseconds / 1000d) * 1000d;
        return (TimeSpan.FromMilliseconds(roundedMs), actual);
    }

    /// <summary>
    /// 把已结束任务的实际运行时长记入预算账本（TASK367）— 只读快照，不干预任何任务；
    /// 只在摘要构建时调用，重复调用按句柄幂等。
    /// </summary>
    private async Task RecordCompletedAsync(CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        if (_shellRegistry is not null) {
            var tasks = await _shellRegistry.ListTasksAsync(cancellationToken).ConfigureAwait(false);
            foreach (var task in tasks) {
                if (task.Status is TaskExecutionStatus.Pending or TaskExecutionStatus.Running)
                    continue;
                var actual = task.ActiveElapsed > TimeSpan.Zero
                    ? task.ActiveElapsed
                    : task.CompletedAt is { } completed ? completed - (task.StartedAt ?? task.CreatedAt) : TimeSpan.Zero;
                if (actual > TimeSpan.Zero)
                    RecordCompletion(ToolTaskBudgetLedger.CategoryShell, task.TaskId.Value, task.Command, actual, ShellBudget, now);
            }
        }

        ReconcileProcessObservations(now);

        if (_buildQueue is not null) {
            foreach (var build in _buildQueue.GetStatus().RecentBuilds) {
                if (build.Status is not (BuildQueueEntryStatus.Completed or BuildQueueEntryStatus.Failed or BuildQueueEntryStatus.Cancelled))
                    continue;
                if (build.StartedAt is not { } started || build.CompletedAt is not { } completed)
                    continue;
                var actual = completed - started;
                if (actual > TimeSpan.Zero)
                    RecordCompletion(ToolTaskBudgetLedger.CategoryBuild, build.BuildId.Value, build.Request.Command, actual, BuildBudget, now);
            }
        }

        if (_toolTaskHost is not null) {
            foreach (var task in _toolTaskHost.List()) {
                if (task.Status == ToolTaskStatus.Running || task.Elapsed <= TimeSpan.Zero)
                    continue;
                var subject = string.IsNullOrWhiteSpace(task.Subject) ? task.ToolName : task.Subject;
                RecordCompletion(ToolTaskBudgetLedger.CategoryToolTask, task.TaskId.Value, subject, task.Elapsed, DefaultToolBudget, now);
            }
        }

        if (_agents is not null)
            await RecordAgentCompletionsAsync(now, cancellationToken).ConfigureAwait(false);
    }

    private async Task RecordAgentCompletionsAsync(DateTimeOffset now, CancellationToken cancellationToken) {
        if (_agents is null)
            return;
        var results = await _agents.GetAllResultsAsync(cancellationToken).ConfigureAwait(false);
        if (results is null)
            return;
        foreach (var result in results.Values)
            RecordAgentCompletion(result, now);
    }

    private void RecordAgentCompletion(SubAgentResult result, DateTimeOffset now) {
        if (result.ExecutionTimeMs is not { } ms || ms <= 0)
            return;
        var handle = result.AgentId.Value;
        if (string.IsNullOrWhiteSpace(handle))
            return;
        RecordCompletion(ToolTaskBudgetLedger.CategoryAgent, handle, handle, TimeSpan.FromMilliseconds(ms), AgentBudget, now);
    }

    /// <summary>
    /// 前台进程表的完成对账 — 进程退出后条目直接从 map 摘除、没有终态快照，
    /// 只能按"上次观测到的活跃时长"在消失时补记；后台化进程由 shell 注册表终态承载，不在此重复记账。
    /// </summary>
    private void ReconcileProcessObservations(DateTimeOffset now) {
        if (_toolMap is null)
            return;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in _toolMap.GetAll().Values) {
            if (info.BackgroundTaskId is { IsEmpty: false })
                continue;
            if (JccFeatureFlags.BuildSingleEntryEnabled && BuildCommandDetector.IsBuildCommand(info.Command))
                continue;

            var key = $"{info.ProcessId}:{info.StartTime.ToUniversalTime().Ticks}";
            seen.Add(key);
            var active = _toolMap.ActiveElapsed(info);
            var subject = string.IsNullOrWhiteSpace(info.Subject) ? info.ToolName.Value : info.Subject;
            _processObservations.AddOrUpdate(
                key,
                new ProcessBudgetObservation(subject, active, info.StartTime),
                (_, existing) => existing with {
                    LastActiveElapsed = active > existing.LastActiveElapsed ? active : existing.LastActiveElapsed,
                });
        }

        foreach (var pair in _processObservations) {
            if (seen.Contains(pair.Key))
                continue;
            if (!_processObservations.TryRemove(pair.Key, out var gone))
                continue;
            var actual = gone.LastActiveElapsed > TimeSpan.Zero
                ? gone.LastActiveElapsed
                : now.UtcDateTime - gone.StartedAt;
            if (actual > TimeSpan.Zero)
                RecordCompletion(ToolTaskBudgetLedger.CategoryProcess, pair.Key, gone.Subject, actual, ProcessBudget, now);
        }
    }

    /// <summary>组装并写入一条预算记录 — 超预算按本次运行"当时"生效的预算判定，写入后供下一次同类任务校准。</summary>
    private void RecordCompletion(string category, string handle, string? subject, TimeSpan actual, TimeSpan configuredBudget, DateTimeOffset finishedAt) {
        if (string.IsNullOrWhiteSpace(handle) || actual <= TimeSpan.Zero)
            return;

        var (effective, _) = ResolveBudget(category, configuredBudget);
        var record = new ToolTaskBudgetRecord {
            Category = category,
            Handle = handle,
            Subject = string.IsNullOrWhiteSpace(subject) ? string.Empty : WaitTarget.TruncateTail(subject.Trim()),
            ActualMs = (long)Math.Round(actual.TotalMilliseconds),
            BudgetMs = (long)Math.Round(effective.TotalMilliseconds),
            Overrun = actual > effective,
            FinishedAtMs = finishedAt.ToUnixTimeMilliseconds(),
        };
        if (_budgetLedger.Record(record))
            Diag.WriteLine($"[BUDGET-LEDGER] record category={record.Category} handle={record.Handle} actualMs={record.ActualMs} budgetMs={record.BudgetMs} overrun={record.Overrun}");
    }

    /// <summary>按目标键分组 — 组内按发起顺序，组间按最早发起时间；无时间戳的排最后。</summary>
    private static List<List<DigestEntry>> GroupEntries(List<DigestEntry> entries) =>
        entries
            .GroupBy(e => e.GroupKey, StringComparer.Ordinal)
            .Select(g => g.OrderBy(e => e.StartedAt ?? DateTimeOffset.MaxValue).ThenBy(e => e.Seq).ToList())
            .OrderBy(g => g[0].StartedAt ?? DateTimeOffset.MaxValue)
            .ThenBy(g => g[0].Seq)
            .ToList();

    /// <summary>渲染一组同目标等待 — 行首是目标，句柄退到行内；句柄过多时只列前几个。</summary>
    private static string FormatGroup(List<DigestEntry> group) {
        var shown = group.Count > MaxHandlesPerGroup ? group.Take(MaxHandlesPerGroup).ToList() : group;
        var members = string.Join("｜", shown.Select(e =>
            $"{e.Display} {e.TimeLabel} {FormatDuration(e.Elapsed)}{StartSuffix(e.StartedAt)}{RetrySuffix(e.RetryNote)}{BudgetSuffix(e)}"));
        var overflow = group.Count - shown.Count;
        var duplicate = group.Count <= 1
            ? string.Empty
            : overflow > 0
                ? $"（同目标共 {group.Count} 路，可关/替/留，其余 {overflow} 路省略）"
                : $"（同目标 {group.Count} 路，可关/替/留）";
        // 主题为空时用句柄兜底：行首留空会变成"- ：…"，读不出在等什么
        var subject = string.IsNullOrWhiteSpace(group[0].Subject) ? group[0].Display : group[0].Subject;
        return $"- {WaitTarget.TruncateTail(subject)}：{members}{duplicate}";
    }

    /// <summary>
    /// 目标键归一 — 空白键一律回退到句柄键。
    /// 若把空串当成合法键，所有"未提取到目标"的条目会合并成同一组，把不同目标显示成一个 —— 这比多一行危险得多。
    /// </summary>
    private static string KeyOrFallback(string? waitKey, string fallback) =>
        string.IsNullOrWhiteSpace(waitKey) ? fallback : waitKey;

    /// <summary>旧渲染的前缀截断 — 只在开关关闭时使用，保持与改造前逐字一致。</summary>
    private static string TruncatePrefix(string? text) {
        var normalized = (text ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return normalized.Length <= MaxCommandChars
            ? normalized
            : string.Concat(normalized.AsSpan(0, MaxCommandChars - 1), "…");
    }

    /// <summary>编译目标 — 取命令里第一个项目/解决方案/脚本文件名；取不到时回退命令尾（DSG059）。</summary>
    private static string BuildSubject(string? command) {
        if (string.IsNullOrWhiteSpace(command))
            return "编译";

        foreach (var token in command.Split([' ', '\t', '"', '\''], StringSplitOptions.RemoveEmptyEntries)) {
            if (token.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                || token.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                || token.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
                || token.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                return WaitTarget.TruncateTail(LastPathSegment(token));
        }

        return WaitTarget.TruncateTail(command);
    }

    /// <summary>路径尾段 — 同时认 <c>\</c> 与 <c>/</c>。</summary>
    private static string LastPathSegment(string path) {
        var slash = path.LastIndexOfAny(['\\', '/']);
        return slash >= 0 ? path[(slash + 1)..] : path;
    }

    /// <summary>构造闸门拒绝/回执用的运行中句柄清单（按目标分组顺序）。</summary>
    private static List<RunningHandle> BuildRunningHandles(List<DigestEntry> entries) {
        var result = new List<RunningHandle>();
        foreach (var group in GroupEntries(entries)) {
            foreach (var entry in group) {
                result.Add(new RunningHandle(
                    entry.Token, entry.Subject, FormatDuration(entry.Elapsed), group.Count) {
                    ActiveElapsed = entry.Elapsed,
                    StartedAt = entry.StartedAt,
                    InspectHint = entry.InspectHint,
                });
            }
        }
        return result;
    }

    /// <summary>单个目标键下的并行等待数。</summary>
    private static int GroupSize(List<DigestEntry> entries, string groupKey) =>
        entries.Count(e => e.GroupKey.Equals(groupKey, StringComparison.Ordinal));

    /// <summary>从证据/说明里提取句柄令牌 — 只认可复制进工具的三种形态。</summary>
    private static List<string> ExtractHandleTokens(string text) {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in ToolTaskHandle().Matches(text)) {
            if (seen.Add(match.Value))
                tokens.Add(match.Value);
        }
        foreach (Match match in BackgroundTaskHandle().Matches(text)) {
            if (seen.Add(match.Value))
                tokens.Add(match.Value);
        }
        foreach (Match match in PidHandle().Matches(text)) {
            var token = match.Groups[1].Value;
            if (seen.Add(token))
                tokens.Add(token);
        }
        return tokens;
    }

    /// <summary>托管工具任务句柄（<c>tooltask-ab12cd34</c>）。</summary>
    [GeneratedRegex(@"tooltask-[0-9a-fA-F]{4,}", RegexOptions.CultureInvariant)]
    private static partial Regex ToolTaskHandle();

    /// <summary>shell 后台任务句柄（<c>local_bash_9c8d</c>）。</summary>
    [GeneratedRegex(@"local_bash_[A-Za-z0-9_\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex BackgroundTaskHandle();

    /// <summary>进程号（<c>PID 4242</c> / <c>pid=4242</c> / <c>pid:4242</c>）。</summary>
    [GeneratedRegex(@"(?:PID|pid)\s*[:=#]?\s*(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex PidHandle();

    /// <summary>起跑时刻后缀（本地时区）；没有时间戳时不写。</summary>
    private static string StartSuffix(DateTimeOffset? startedAt) =>
        startedAt is { } value ? $"（起 {value.ToLocalTime():HH:mm}）" : string.Empty;

    /// <summary>托管重试后缀（DSG066）；没有重试信息时不写。</summary>
    private static string RetrySuffix(string? retryNote) =>
        string.IsNullOrWhiteSpace(retryNote) ? string.Empty : $"（{retryNote}）";

    /// <summary>
    /// 预算软提示（TASK366 / TASK367）— 活跃时长达到预算 WarnPercent% 才出现；开关关闭或无预算时不写。
    /// 预算来自上次超时校准时，后缀注明校准依据，让 AI 知道这个数字从哪来。
    /// </summary>
    private static string BudgetSuffix(DigestEntry entry) {
        if (!JccFeatureFlags.ToolTaskBudgetEnabled || !JccFeatureFlags.ToolTaskBudgetNoticeEnabled)
            return string.Empty;
        if (entry.Budget is not { } budget || budget <= TimeSpan.Zero)
            return string.Empty;

        // 活跃时钟未接入（ActiveElapsed 为零，如 bash 卸载出的后台 shell 任务）时退回起跑墙钟，
        // 否则预算占比恒为 0%，软提示永远不出现（TASK366 真机二值验收发现）。
        var elapsed = entry.Elapsed;
        if (elapsed <= TimeSpan.Zero && entry.StartedAt is { } started) {
            var wall = DateTimeOffset.UtcNow - started;
            if (wall > TimeSpan.Zero)
                elapsed = wall;
        }
        var percent = elapsed.TotalMilliseconds / budget.TotalMilliseconds * 100;
        if (percent < BudgetWarnPercent)
            return string.Empty;
        var calibration = entry.BudgetCalibratedFrom is { } from
            ? $"，按上次超时 {FormatDuration(from)} 校准"
            : string.Empty;
        return percent >= 100
            ? $"（已用 {percent:0}%，超出预算 {FormatDuration(budget)}{calibration}）"
            : $"（已用预算 {percent:0}%，预算 {FormatDuration(budget)}{calibration}）";
    }

    /// <summary>DateTime → DateTimeOffset；Unspecified 按本地时间解释（展示口径，不参与计算）。</summary>
    private static DateTimeOffset? ToOffset(DateTime? value) => value switch {
        null => null,
        { Kind: DateTimeKind.Utc } utc => new DateTimeOffset(utc),
        { Kind: DateTimeKind.Unspecified } local => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)),
        { } other => new DateTimeOffset(other),
    };

    /// <summary>DateTimeOffset 直通（子代理启动时刻已是偏移量）。</summary>
    private static DateTimeOffset? ToOffset(DateTimeOffset? value) => value;

    /// <summary>时长短格式 — 秒级不进分钟、分钟级不丢秒。</summary>
    internal static string FormatDuration(TimeSpan duration) {
        var seconds = (int)Math.Max(0, duration.TotalSeconds);
        if (seconds < 60)
            return $"{seconds}s";
        if (seconds < 3600)
            return $"{seconds / 60}m{seconds % 60:00}s";
        return $"{seconds / 3600}h{seconds % 3600 / 60:00}m";
    }

    /// <summary>一条运行中句柄的投影 — 分组、展示、闸门校验、旧渲染共用同一份身份。</summary>
    /// <param name="GroupKey">目标键（同键合并成一行）。</param>
    /// <param name="Subject">人读主题。</param>
    /// <param name="Display">展示用句柄（<c>PID 4242</c> / <c>tooltask-1a2b</c>）。</param>
    /// <param name="RawLabel">旧渲染用的原始文本（命令 / 工具名 / 子代理描述）。</param>
    /// <param name="Token">可复制/可比对的句柄令牌（<c>4242</c>）。</param>
    /// <param name="TimeLabel">时长口径（活跃 / 子代理，已跑）。</param>
    /// <param name="Elapsed">已等时长。</param>
    /// <param name="StartedAt">起跑时刻。</param>
    /// <param name="Seq">收集顺序（同刻度的稳定排序）。</param>
    /// <param name="RetryNote">托管重试行内说明（DSG066）；无重试时为 null。</param>
    private sealed record DigestEntry(
        string GroupKey,
        string Subject,
        string Display,
        string RawLabel,
        string Token,
        string TimeLabel,
        TimeSpan Elapsed,
        DateTimeOffset? StartedAt,
        int Seq,
        string? RetryNote = null) {
        /// <summary>主动查看入口（按来源类型填充，供感知句柄提示 AI 用哪个工具查询）。</summary>
        public string InspectHint { get; init; } = string.Empty;

        /// <summary>预算类别（TASK367）；空串表示该条目来源不参与预算记账。</summary>
        public string Category { get; init; } = string.Empty;

        /// <summary>该来源的运行时长预算（TASK366 / TASK367 校准后）；null 表示不参与预算提示。</summary>
        public TimeSpan? Budget { get; init; }

        /// <summary>预算按上次超时校准时的上次实际耗时（TASK367）；未校准时为 null。</summary>
        public TimeSpan? BudgetCalibratedFrom { get; init; }
    }

    /// <summary>前台进程预算观测 — 进程在 map 中消失时用它补记实际运行时长（TASK367）。</summary>
    /// <param name="Subject">人读主题。</param>
    /// <param name="LastActiveElapsed">最后一次观测到的活跃时长。</param>
    /// <param name="StartedAt">进程启动时刻（墙钟兜底）。</param>
    private sealed record ProcessBudgetObservation(string Subject, TimeSpan LastActiveElapsed, DateTime StartedAt);
}
