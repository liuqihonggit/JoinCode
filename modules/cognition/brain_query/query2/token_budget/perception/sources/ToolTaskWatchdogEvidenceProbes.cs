namespace Core.Query.Perception;

/// <summary>看门狗证据探针 — 每个零件贡献一段证据，由收集器按 <see cref="Order"/> 组合。</summary>
public interface IToolTaskWatchdogEvidenceProbe {
    /// <summary>探针名（异常降级时用于 <c>{Name}=error</c>）。</summary>
    string Name { get; }

    /// <summary>输出顺序（越小越靠前）；不依赖 YAML 行序。</summary>
    int Order { get; }

    /// <summary>收集当前任务的证据片段；无证据返回 null。</summary>
    /// <param name="snapshot">任务快照。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken);
}

/// <summary>证据探针链收集器 — 按显式顺序收集证据，单探针失败降级而不阻塞整次扫描。</summary>
public sealed class ToolTaskWatchdogEvidenceCollector {
    private readonly IReadOnlyList<IToolTaskWatchdogEvidenceProbe> _probes;

    /// <summary>按探针集合创建收集器（内部按 <see cref="IToolTaskWatchdogEvidenceProbe.Order"/> 排序）。</summary>
    /// <param name="probes">证据探针集合。</param>
    public ToolTaskWatchdogEvidenceCollector(IEnumerable<IToolTaskWatchdogEvidenceProbe> probes) {
        ArgumentNullException.ThrowIfNull(probes);
        _probes = probes
            .OrderBy(static probe => probe.Order)
            .ThenBy(static probe => probe.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>按旧构造参数组装默认 6 个探针（兼容独立宿主与单测）。</summary>
    /// <param name="systemActuator">系统执行器任务表（可选）。</param>
    /// <param name="mailbox">代理通知队列（可选）。</param>
    /// <param name="lockProbe">锁等待探针（可选）。</param>
    /// <param name="networkProbe">网络重连探针（可选）。</param>
    public static ToolTaskWatchdogEvidenceCollector CreateDefault(
        ISystemActuatorRegistry? systemActuator = null,
        IAgentNotificationQueue? mailbox = null,
        ILockWaitProbe? lockProbe = null,
        INetworkReconnectProbe? networkProbe = null) =>
        new([
            new ProgressEvidenceProbe(),
            new ShellTaskEvidenceProbe(systemActuator),
            new McpContextEvidenceProbe(),
            new AgentMailboxEvidenceProbe(mailbox),
            new LockWaitEvidenceProbe(lockProbe),
            new NetworkReconnectEvidenceProbe(networkProbe),
        ]);

    /// <summary>执行全部探针并拼成 <c>证据: ...</c> 文本。</summary>
    /// <param name="snapshot">任务快照。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<string> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        var parts = new List<string>();
        foreach (var probe in _probes) {
            try {
                if (await probe.CollectAsync(snapshot, cancellationToken).ConfigureAwait(false) is { Length: > 0 } part)
                    parts.Add(part);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                Diag.WriteLine($"[WATCHDOG] evidence probe failed probe={probe.Name}: {ex.Message}");
                parts.Add($"{probe.Name}=error");
            }
        }
        return "证据: " + (parts.Count == 0 ? "无可用探针" : string.Join("; ", parts));
    }
}

/// <summary>进度证据 — 最近一次工具进度类型与截断文本。</summary>
public sealed class ProgressEvidenceProbe : IToolTaskWatchdogEvidenceProbe {
    /// <inheritdoc />
    public string Name => "progress";

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        var part = snapshot.LastProgress is { } progress
            ? $"progress={progress.ProgressType} {ToolTaskWatchdogText.Truncate(progress.Message, 120)}"
            : null;
        return Task.FromResult(part);
    }
}

/// <summary>Shell 任务证据 — 从系统执行器读取任务状态、活跃耗时与退出码。</summary>
public sealed class ShellTaskEvidenceProbe : IToolTaskWatchdogEvidenceProbe {
    private readonly ISystemActuatorRegistry? _systemActuator;

    /// <summary>创建 Shell 证据探针。</summary>
    /// <param name="systemActuator">系统执行器任务表（可选；未装配则无证据）。</param>
    public ShellTaskEvidenceProbe(ISystemActuatorRegistry? systemActuator = null) {
        _systemActuator = systemActuator;
    }

    /// <inheritdoc />
    public string Name => "shell";

    /// <inheritdoc />
    public int Order => 20;

    /// <inheritdoc />
    public async Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        if (_systemActuator is null || snapshot.LastProgress is not { Extra: var extra })
            return null;
        if (!extra.TryGetValue("taskId", out var taskIdElement)
            || taskIdElement.GetString() is not { Length: > 0 } shellTaskId)
            return null;

        var task = await _systemActuator.GetTaskAsync(TaskId.From(shellTaskId), cancellationToken).ConfigureAwait(false);
        return task is null
            ? null
            : $"shell={task.Status} active={ToolTaskWatchdogText.Format(task.ActiveElapsed)} exit={task.ExitCode} " +
              $"stderr={ToolTaskWatchdogText.Truncate(task.Stderr, 80)}";
    }
}

/// <summary>MCP 上下文证据 — 从最近进度附加信息读取服务名与状态。</summary>
public sealed class McpContextEvidenceProbe : IToolTaskWatchdogEvidenceProbe {
    /// <inheritdoc />
    public string Name => "mcp";

    /// <inheritdoc />
    public int Order => 30;

    /// <inheritdoc />
    public Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        if (snapshot.LastProgress is not { Extra: var extra }
            || !extra.TryGetValue("serverName", out var server)
            || server.GetString() is not { Length: > 0 } serverName) {
            return Task.FromResult<string?>(null);
        }

        var status = extra.TryGetValue("status", out var statusElement) ? statusElement.GetString() : null;
        return Task.FromResult<string?>($"mcp={serverName} status={status}");
    }
}

/// <summary>代理邮箱证据 — 待处理通知深度。</summary>
public sealed class AgentMailboxEvidenceProbe : IToolTaskWatchdogEvidenceProbe {
    private readonly IAgentNotificationQueue? _mailbox;

    /// <summary>创建邮箱证据探针。</summary>
    /// <param name="mailbox">代理通知队列（可选；未装配写 unknown）。</param>
    public AgentMailboxEvidenceProbe(IAgentNotificationQueue? mailbox = null) {
        _mailbox = mailbox;
    }

    /// <inheritdoc />
    public string Name => "agent-mailbox";

    /// <inheritdoc />
    public int Order => 40;

    /// <inheritdoc />
    public Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        string part;
        if (_mailbox is null)
            part = "agent-mailbox=unknown";
        else
            part = _mailbox.HasPendingNotifications
                ? $"agent-mailbox=pending depth={_mailbox.PendingCount}"
                : "agent-mailbox=empty depth=0";
        return Task.FromResult<string?>(part);
    }
}

/// <summary>锁等待证据 — 等待次数、超时、活跃等待者与最长等待。</summary>
public sealed class LockWaitEvidenceProbe : IToolTaskWatchdogEvidenceProbe {
    private readonly ILockWaitProbe? _lockProbe;

    /// <summary>创建锁等待证据探针。</summary>
    /// <param name="lockProbe">锁等待探针（可选；未装配写 unknown）。</param>
    public LockWaitEvidenceProbe(ILockWaitProbe? lockProbe = null) {
        _lockProbe = lockProbe;
    }

    /// <inheritdoc />
    public string Name => "lock";

    /// <inheritdoc />
    public int Order => 50;

    /// <inheritdoc />
    public Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        string part;
        if (_lockProbe?.TryGetSnapshot() is not { } lockEvidence)
            part = "lock=unknown";
        else if (lockEvidence.TotalWaits == 0 && lockEvidence.ActiveWaiters == 0)
            part = "lock=idle waits=0";
        else
            part = $"lock=waits:{lockEvidence.TotalWaits} timeouts:{lockEvidence.TimeoutCount} " +
                   $"active:{lockEvidence.ActiveWaiters} max:{ToolTaskWatchdogText.Format(lockEvidence.MaxWait)}";
        return Task.FromResult<string?>(part);
    }
}

/// <summary>网络重连证据 — 尝试、成功、失败、放弃与活跃重连数。</summary>
public sealed class NetworkReconnectEvidenceProbe : IToolTaskWatchdogEvidenceProbe {
    private readonly INetworkReconnectProbe? _networkProbe;

    /// <summary>创建网络重连证据探针。</summary>
    /// <param name="networkProbe">网络重连探针（可选；未装配写 unknown）。</param>
    public NetworkReconnectEvidenceProbe(INetworkReconnectProbe? networkProbe = null) {
        _networkProbe = networkProbe;
    }

    /// <inheritdoc />
    public string Name => "network";

    /// <inheritdoc />
    public int Order => 60;

    /// <inheritdoc />
    public Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        string part;
        if (_networkProbe?.TryGetSnapshot() is not { } network)
            part = "network=unknown";
        else if (network.Attempts == 0 && network.ActiveReconnects == 0)
            part = "network=idle attempts=0";
        else
            part = $"network=attempts:{network.Attempts} ok:{network.Successes} failed:{network.Failures} " +
                   $"gaveup:{network.GiveUps} active:{network.ActiveReconnects}";
        return Task.FromResult<string?>(part);
    }
}