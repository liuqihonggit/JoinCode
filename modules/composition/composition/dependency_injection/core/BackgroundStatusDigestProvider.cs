namespace Core.DependencyInjection;

/// <summary>
/// 后台现状投影实现 — 每轮"后台有什么"的紧凑摘要与闸门 6 句柄校验（ADR 0198）。
/// <para>
/// 数据面与 <c>shell_background_list</c> 同一口径（四类运行中句柄）：
/// shell 后台注册表 / 前台进程生命周期表 / 托管工具任务 / 后台子代理。
/// 所有依赖均可选：未装配的宿主对应来源静默跳过（单元测试与独立宿主保持旧行为）。
/// </para>
/// </summary>
public sealed class BackgroundStatusDigestProvider : IBackgroundStatusDigest {
    /// <summary>摘要最多列出的条目数 — 注入面是"现状提醒"不是审计视图，超出部分折叠。</summary>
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
    }

    /// <inheritdoc />
    public async Task<string?> BuildDigestAsync(CancellationToken cancellationToken = default) {
        try {
            var entries = await CollectEntriesAsync(cancellationToken).ConfigureAwait(false);
            if (entries.Count == 0)
                return null;

            var builder = new StringBuilder();
            builder.AppendLine(IBackgroundStatusDigest.MessageOpenTag);
            builder.AppendLine($"后台还有 {entries.Count} 项在跑（查看：shell_background_list / tool_task_list）");
            foreach (var entry in entries.Take(MaxEntries))
                builder.AppendLine(entry);
            if (entries.Count > MaxEntries)
                builder.AppendLine($"…其余 {entries.Count - MaxEntries} 项省略");
            builder.AppendLine("等待完成选 round_gate=6 等候后台；短期阻塞用 shell_background_output。");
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

    /// <summary>收集四类运行中句柄的摘要行 — registry 与进程表按 BackgroundTaskId 去重。</summary>
    private async Task<List<string>> CollectEntriesAsync(CancellationToken cancellationToken) {
        var entries = new List<string>();
        var shellTaskIds = new HashSet<string>(StringComparer.Ordinal);

        if (_shellRegistry is not null) {
            var tasks = await _shellRegistry.ListTasksAsync(cancellationToken).ConfigureAwait(false);
            foreach (var task in tasks
                .Where(t => t.Status is TaskExecutionStatus.Pending or TaskExecutionStatus.Running)
                .OrderBy(t => t.CreatedAt)) {
                shellTaskIds.Add(task.TaskId);
                entries.Add($"- [{task.TaskId}] {Truncate(task.Command)}（活跃 {FormatDuration(task.ActiveElapsed)}）");
            }
        }

        if (_toolMap is not null) {
            foreach (var info in _toolMap.GetAll().Values.OrderBy(i => i.StartTime)) {
                // 已转后台的进程由 registry 那条覆盖，避免同一进程出现两行
                if (info.BackgroundTaskId is { Length: > 0 } taskId && shellTaskIds.Contains(taskId))
                    continue;
                entries.Add($"- [PID {info.ProcessId}] {Truncate(info.ToolName)}（活跃 {FormatDuration(_toolMap.ActiveElapsed(info))}）");
            }
        }

        if (_toolTaskHost is not null) {
            foreach (var task in _toolTaskHost.List()
                .Where(t => t.Status == ToolTaskStatus.Running)
                .OrderBy(t => t.StartedAt)) {
                entries.Add($"- [{task.TaskId}] {Truncate(task.ToolName)}（活跃 {FormatDuration(task.Elapsed)}）");
            }
        }

        if (_agents is not null) {
            var running = await _agents.GetRunningAgentsAsync(cancellationToken).ConfigureAwait(false);
            foreach (var agent in running.OrderBy(a => a.StartedAt ?? DateTime.MinValue)) {
                // 子代理没有活跃时钟，墙钟如实标成"已跑"（ADR 0177 展示口径）
                var elapsed = agent.StartedAt is { } started
                    ? TimeSpan.FromSeconds(Math.Max(0, (DateTime.UtcNow - started).TotalSeconds))
                    : TimeSpan.Zero;
                entries.Add($"- [{agent.Id}] {Truncate(agent.Description)}（子代理，已跑 {FormatDuration(elapsed)}）");
            }
        }

        return entries;
    }

    /// <summary>截断命令/描述到一行可读长度。</summary>
    private static string Truncate(string text) {
        var normalized = text.ReplaceLineEndings(" ").Trim();
        return normalized.Length <= MaxCommandChars
            ? normalized
            : string.Concat(normalized.AsSpan(0, MaxCommandChars - 1), "…");
    }

    /// <summary>时长短格式 — 秒级不进分钟、分钟级不丢秒。</summary>
    internal static string FormatDuration(TimeSpan duration) {
        var seconds = (int)Math.Max(0, duration.TotalSeconds);
        if (seconds < 60)
            return $"{seconds}s";
        if (seconds < 3600)
            return $"{seconds / 60}m{seconds % 60:00}s";
        return $"{seconds / 3600}h{seconds % 3600 / 60:00}m";
    }
}
