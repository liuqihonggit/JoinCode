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
    internal const int MaxEntries = 5;

    /// <summary>单条命令/描述的截断长度 — 一行一条，避免长命令撑爆摘要。</summary>
    internal const int MaxCommandChars = 40;

    private readonly ISystemActuatorRegistry? _shellRegistry;
    private readonly SessionToolMap? _toolMap;
    private readonly IToolTaskHost? _toolTaskHost;
    private readonly IAgentLifecycleManager? _agents;
    private readonly ILogger<BackgroundStatusDigestProvider>? _logger;

    /// <summary>构造函数 — 所有来源可选，缺省表示该宿主未装配对应能力。</summary>
    /// <param name="shellRegistry">shell 后台任务注册表（可选）。</param>
    /// <param name="toolMap">会话工具生命周期表（可选）。</param>
    /// <param name="toolTaskHost">托管工具任务宿主（可选）。</param>
    /// <param name="agents">子代理生命周期管理器（可选）。</param>
    /// <param name="logger">日志记录器（可选）。</param>
    public BackgroundStatusDigestProvider(
        ISystemActuatorRegistry? shellRegistry = null,
        SessionToolMap? toolMap = null,
        IToolTaskHost? toolTaskHost = null,
        IAgentLifecycleManager? agents = null,
        ILogger<BackgroundStatusDigestProvider>? logger = null) {
        _shellRegistry = shellRegistry;
        _toolMap = toolMap;
        _toolTaskHost = toolTaskHost;
        _agents = agents;
        _logger = logger;

        // 启动诊断：两个投影开关必须有据可查（AGENTS.md §3.2-10）；构造发生在容器装配期，只打一次。
        Diag.WriteLine($"[BG-PROJECTION] waitTarget={JccFeatureFlags.BackgroundWaitTargetEnabled} notifyCompact={JccFeatureFlags.NotifyCompactionEnabled}");
    }

    /// <inheritdoc />
    public async Task<string?> BuildDigestAsync(CancellationToken cancellationToken = default) {
        try {
            var entries = await CollectEntriesAsync(cancellationToken).ConfigureAwait(false);
            if (entries.Count == 0)
                return null;

            var groups = GroupEntries(entries);
            var duplicateExtra = groups.Sum(g => Math.Max(0, g.Count - 1));

            var builder = new StringBuilder();
            builder.AppendLine(IBackgroundStatusDigest.MessageOpenTag);
            builder.AppendLine(duplicateExtra > 0
                ? $"后台还有 {entries.Count} 项在跑（其中 {duplicateExtra} 路与其它路同目标；查看：shell_background_list / tool_task_list）"
                : $"后台还有 {entries.Count} 项在跑（查看：shell_background_list / tool_task_list）");
            foreach (var group in groups.Take(MaxEntries))
                builder.AppendLine(FormatGroup(group));
            if (groups.Count > MaxEntries)
                builder.AppendLine($"…其余 {groups.Count - MaxEntries} 组省略");
            builder.AppendLine(duplicateExtra > 0
                ? "等待完成选 round_gate=6 等候后台；同目标只留一路（多余句柄用 tool_task_cancel / shell_background_cancel）。"
                : "等待完成选 round_gate=6 等候后台；短期阻塞用 shell_background_output。");
            builder.Append("</background-status>");
            return builder.ToString();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // 摘要只是提醒，构建失败不得影响回合（ADR 0198 失败降级）
            _logger?.LogWarning(ex, "[BackgroundStatusDigest] 摘要构建失败，本轮跳过注入");
            return null;
        }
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
            var tokens = ExtractHandleTokens($"{evidence} {note}");
            if (tokens.Count == 0)
                return new AwaitHandleCheck(entries.Count > 0, [], [], running);

            var matched = new List<RunningHandle>();
            var unmatched = new List<string>();
            foreach (var token in tokens) {
                var hits = entries.Where(e => e.Token.Equals(token, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0) {
                    unmatched.Add(token);
                    continue;
                }
                foreach (var hit in hits) {
                    matched.Add(new RunningHandle(
                        hit.Token, hit.Subject, FormatDuration(hit.Elapsed), GroupSize(entries, hit.GroupKey)));
                }
            }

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

    /// <summary>收集四类运行中句柄 — registry 与进程表按 BackgroundTaskId 去重。</summary>
    private async Task<List<DigestEntry>> CollectEntriesAsync(CancellationToken cancellationToken) {
        var entries = new List<DigestEntry>();
        var shellTaskIds = new HashSet<string>(StringComparer.Ordinal);
        var seq = 0;

        if (_shellRegistry is not null) {
            var tasks = await _shellRegistry.ListTasksAsync(cancellationToken).ConfigureAwait(false);
            foreach (var task in tasks
                .Where(t => t.Status is TaskExecutionStatus.Pending or TaskExecutionStatus.Running)
                .OrderBy(t => t.CreatedAt)) {
                shellTaskIds.Add(task.TaskId);
                var (subject, waitKey) = WaitTarget.FromCommand(task.Command);
                entries.Add(new DigestEntry(
                    waitKey ?? $"shell:{task.TaskId}",
                    subject,
                    task.TaskId,
                    task.TaskId,
                    "活跃",
                    task.ActiveElapsed,
                    ToOffset(task.CreatedAt),
                    seq++));
            }
        }

        if (_toolMap is not null) {
            foreach (var info in _toolMap.GetAll().Values.OrderBy(i => i.StartTime)) {
                // 已转后台的进程由 registry 那条覆盖，避免同一进程出现两行
                if (info.BackgroundTaskId is { Length: > 0 } taskId && shellTaskIds.Contains(taskId))
                    continue;
                entries.Add(new DigestEntry(
                    $"process:{info.ProcessId}",
                    WaitTarget.TruncateTail(info.ToolName),
                    $"PID {info.ProcessId}",
                    info.ProcessId.ToString(),
                    "活跃",
                    _toolMap.ActiveElapsed(info),
                    null,
                    seq++));
            }
        }

        if (_toolTaskHost is not null) {
            foreach (var task in _toolTaskHost.List()
                .Where(t => t.Status == ToolTaskStatus.Running)
                .OrderBy(t => t.StartedAt)) {
                entries.Add(new DigestEntry(
                    task.WaitKey ?? $"task:{task.TaskId}",
                    string.IsNullOrWhiteSpace(task.Subject) ? task.ToolName : task.Subject,
                    task.TaskId,
                    task.TaskId,
                    "活跃",
                    task.Elapsed,
                    ToOffset(task.StartedAt),
                    seq++));
            }
        }

        if (_agents is not null) {
            var running = await _agents.GetRunningAgentsAsync(cancellationToken).ConfigureAwait(false);
            foreach (var agent in running.OrderBy(a => a.StartedAt ?? DateTime.MinValue)) {
                // 子代理没有活跃时钟，墙钟如实标成"已跑"（ADR 0177 展示口径）
                var elapsed = agent.StartedAt is { } started
                    ? TimeSpan.FromSeconds(Math.Max(0, (DateTime.UtcNow - started).TotalSeconds))
                    : TimeSpan.Zero;
                entries.Add(new DigestEntry(
                    $"agent:{agent.Id}",
                    WaitTarget.TruncateTail(agent.Description),
                    agent.Id,
                    agent.Id,
                    "子代理，已跑",
                    elapsed,
                    ToOffset(agent.StartedAt),
                    seq++));
            }
        }

        return entries;
    }

    /// <summary>按目标键分组 — 组内按发起顺序，组间按最早发起时间；无时间戳的排最后。</summary>
    private static List<List<DigestEntry>> GroupEntries(List<DigestEntry> entries) =>
        entries
            .GroupBy(e => e.GroupKey, StringComparer.Ordinal)
            .Select(g => g.OrderBy(e => e.StartedAt ?? DateTimeOffset.MaxValue).ThenBy(e => e.Seq).ToList())
            .OrderBy(g => g[0].StartedAt ?? DateTimeOffset.MaxValue)
            .ThenBy(g => g[0].Seq)
            .ToList();

    /// <summary>渲染一组同目标等待 — 行首是目标，句柄退到行内。</summary>
    private static string FormatGroup(List<DigestEntry> group) {
        var members = string.Join("｜", group.Select(e =>
            $"{e.Display} {e.TimeLabel} {FormatDuration(e.Elapsed)}{StartSuffix(e.StartedAt)}"));
        var duplicate = group.Count > 1 ? $"（同目标 {group.Count} 路）" : string.Empty;
        return $"- {WaitTarget.TruncateTail(group[0].Subject)}：{members}{duplicate}";
    }

    /// <summary>构造闸门拒绝/回执用的运行中句柄清单（按目标分组顺序）。</summary>
    private static List<RunningHandle> BuildRunningHandles(List<DigestEntry> entries) {
        var result = new List<RunningHandle>();
        foreach (var group in GroupEntries(entries)) {
            foreach (var entry in group) {
                result.Add(new RunningHandle(
                    entry.Token, entry.Subject, FormatDuration(entry.Elapsed), group.Count));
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

    /// <summary>一条运行中句柄的投影 — 分组、展示、闸门校验共用同一份身份。</summary>
    /// <param name="GroupKey">目标键（同键合并成一行）。</param>
    /// <param name="Subject">人读主题。</param>
    /// <param name="Display">展示用句柄（<c>PID 4242</c>）。</param>
    /// <param name="Token">可复制/可比对的句柄令牌（<c>4242</c>）。</param>
    /// <param name="TimeLabel">时长口径（活跃 / 子代理，已跑）。</param>
    /// <param name="Elapsed">已等时长。</param>
    /// <param name="StartedAt">起跑时刻。</param>
    /// <param name="Seq">收集顺序（同刻度的稳定排序）。</param>
    private sealed record DigestEntry(
        string GroupKey,
        string Subject,
        string Display,
        string Token,
        string TimeLabel,
        TimeSpan Elapsed,
        DateTimeOffset? StartedAt,
        int Seq);
}
