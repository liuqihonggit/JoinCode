namespace Infrastructure.Diagnostics;

/// <summary>
/// 运行时环境事件路由（DSG072）— 统一规范化事件、写收件箱并按 <see cref="RuntimeEventRules"/> 直接发人工通知。
/// <para>所有异常吞掉只写 Diag，保证环境观测失败不影响工具主流程。</para>
/// </summary>
public sealed class EnvironmentEventRouter {
    private static readonly Lazy<EnvironmentEventRouter> s_default = new(static () =>
        new EnvironmentEventRouter(EnvironmentEventLog.Default, RuntimeEventRules.Default, RuntimeNotifier.Default));

    private readonly EnvironmentEventLog _log;
    private readonly RuntimeEventRules _rules;
    private readonly RuntimeNotifier _notifier;

    /// <summary>按日志/规则/通知器创建实例（测试可注入独立依赖）。</summary>
    public EnvironmentEventRouter(EnvironmentEventLog log, RuntimeEventRules rules, RuntimeNotifier notifier) {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _notifier = notifier ?? throw new ArgumentNullException(nameof(notifier));
    }

    /// <summary>默认实例（~/.jcc/environment）。</summary>
    public static EnvironmentEventRouter Default => s_default.Value;

    /// <summary>规范化事件、写入收件箱并按规则触达人工通知；返回写入后的事件。</summary>
    public EnvironmentEvent Route(EnvironmentEvent evt) {
        ArgumentNullException.ThrowIfNull(evt);
        EnvironmentEvent normalized;
        try {
            if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.EnvironmentInbox))
                return evt;
            var rule = _rules.Resolve(evt.Kind);
            if (!_rules.IsEnabled(rule)) {
                Diag.WriteLine($"[RUNTIME-EVENTS] dropped kind={evt.Kind} category={rule.Category} reason=disabled");
                return evt;
            }
            normalized = Normalize(evt);
            _log.Append(normalized);
            if (rule.Email)
                _notifier.NotifyHuman(normalized, rule);
            return normalized;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-EVENTS] route failed: {ex.GetType().Name}: {ex.Message}");
            return evt;
        }
    }

    /// <summary>上报文件读后被外部修改的事件（写前守卫调用）。</summary>
    public EnvironmentEvent ReportFileStaleWrite(string filePath, long lastWriteMs, long readTimestampMs) {
        var fileName = Path.GetFileName(filePath);
        return Route(new EnvironmentEvent {
            Kind = "file_stale_write",
            Key = filePath,
            OldValue = $"read@{readTimestampMs}",
            NewValue = $"modified@{lastWriteMs}",
            Severity = "warn",
            Source = "file",
            Summary = $"文件在读取后被外部修改，已阻止覆盖：{fileName}",
            Paths = [filePath],
            Evidence = $"read_mtime_ms={readTimestampMs}; current_mtime_ms={lastWriteMs}",
        });
    }

    private static EnvironmentEvent Normalize(EnvironmentEvent evt) {
        var id = string.IsNullOrWhiteSpace(evt.Id) ? Guid.NewGuid().ToString("N")[..12] : evt.Id;
        var ts = string.IsNullOrWhiteSpace(evt.Ts)
            ? DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
            : evt.Ts;
        var severity = string.IsNullOrWhiteSpace(evt.Severity) ? "info" : evt.Severity;
        var summary = string.IsNullOrWhiteSpace(evt.Summary) ? BuildDefaultSummary(evt) : evt.Summary;
        return evt with {
            Id = id,
            Ts = ts,
            Severity = severity,
            Summary = summary,
        };
    }

    private static string BuildDefaultSummary(EnvironmentEvent evt) {
        var value = string.IsNullOrWhiteSpace(evt.NewValue) ? evt.Key : evt.NewValue;
        return string.IsNullOrWhiteSpace(value) ? evt.Kind : $"{evt.Kind}: {value}";
    }
}