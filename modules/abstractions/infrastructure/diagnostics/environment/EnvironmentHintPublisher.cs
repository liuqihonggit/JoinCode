namespace Infrastructure.Diagnostics;

/// <summary>
/// 环境提示发布器（DSG072）— 把规则标记为 hint 的未消费事件格式化为可忽略短提示，
/// 通过 <see cref="ISteerInputMailbox"/> 投递到当前活跃会话的下一个 step。
/// <para>不唤醒空闲会话、不进首轮提示词、失败不影响主流程；消费游标持久化到 env-hints.cursor。</para>
/// </summary>
public sealed class EnvironmentHintPublisher {
    private static readonly Lazy<EnvironmentHintPublisher> s_default = new(static () =>
        new EnvironmentHintPublisher(
            EnvironmentEventLog.Default,
            FileSystemFactory.Create(),
            RuntimeEventRules.Default,
            workingDirectory => EnvironmentMonitor.Default.Observe(workingDirectory)));

    private readonly EnvironmentEventLog _log;
    private readonly IFileSystem _fs;
    private readonly RuntimeEventRules _rules;
    private readonly Action<string?> _observe;

    /// <summary>按日志、文件系统、规则与观测回调创建实例（测试可注入空观测）。</summary>
    public EnvironmentHintPublisher(
        EnvironmentEventLog log,
        IFileSystem fileSystem,
        RuntimeEventRules rules,
        Action<string?>? observe = null) {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _fs = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _observe = observe ?? (_ => { });
    }

    /// <summary>默认实例（~/.jcc/environment + 默认环境观测器）。</summary>
    public static EnvironmentHintPublisher Default => s_default.Value;

    /// <summary>提示消费游标文件。</summary>
    public string CursorPath => Path.Combine(_log.DirectoryPath, "env-hints.cursor");

    /// <summary>
    /// 先按需观测环境，再把未消费的 hint 事件逐条投递到当前活跃会话邮箱；返回投递条数。
    /// 只为规则声明的 hint 事件入队；消费游标覆盖本次扫描到的全部事件。
    /// </summary>
    public int DeliverPending(ISteerInputMailbox mailbox, string sessionId, string? workingDirectory = null) {
        ArgumentNullException.ThrowIfNull(mailbox);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (!FeatureFlagCatalog.GetBool("EnvironmentInbox")) return 0;
        try {
            _observe(workingDirectory);
            var all = _log.ReadAllEvents();
            var cursor = Math.Clamp(ReadCursor(), 0, all.Count);
            if (cursor >= all.Count) return 0;
            var delivered = 0;
            var maxChars = RuntimeEventSettings.HintMaxChars;
            for (var i = cursor; i < all.Count; i++) {
                var evt = all[i];
                var rule = _rules.Resolve(evt.Kind);
                if (!rule.Hint || !_rules.IsEnabled(rule)) continue;
                mailbox.Enqueue(sessionId, FormatHint(evt, maxChars));
                delivered++;
            }
            WriteCursor(all.Count);
            return delivered;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-HINT] deliver failed: {ex.GetType().Name}: {ex.Message}");
            return 0;
        }
    }

    /// <summary>把事件格式化为紧凑、可忽略的 environment_hint XML 文本（供测试与投递共用）。</summary>
    public static string FormatHint(EnvironmentEvent evt, int maxChars) {
        ArgumentNullException.ThrowIfNull(evt);
        var summary = string.IsNullOrWhiteSpace(evt.Summary) ? evt.NewValue : evt.Summary;
        if (string.IsNullOrWhiteSpace(summary)) summary = evt.Kind;
        if (evt.Paths.Count > 0) summary += "；涉及: " + string.Join(", ", evt.Paths.Take(5));
        var content = $"{summary}（可忽略，不阻塞当前任务）";
        if (content.Length > maxChars) content = content[..Math.Max(1, maxChars - 1)] + "…";
        return $"<environment_hint kind=\"{Escape(evt.Kind)}\" ignorable=\"true\">{Escape(content)}</environment_hint>";
    }

    private int ReadCursor() {
        try {
            if (!_fs.FileExists(CursorPath)) return 0;
            var raw = _fs.ReadAllText(CursorPath).AsTask().GetAwaiter().GetResult().Trim();
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : 0;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-HINT] cursor read failed: {ex.Message}");
            return 0;
        }
    }

    private void WriteCursor(int count) {
        try {
            _fs.CreateDirectory(_log.DirectoryPath);
            _fs.WriteAllText(CursorPath, count.ToString(CultureInfo.InvariantCulture)).AsTask().GetAwaiter().GetResult();
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-HINT] cursor write failed: {ex.Message}");
        }
    }

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;
}