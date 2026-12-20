namespace Infrastructure.Diagnostics;

/// <summary>环境变更事件（DSG071/DSG072）— append-only，供惰性收件箱与规则通知共享。</summary>
public sealed record EnvironmentEvent {
    /// <summary>事件短 ID（路由/去重/邮件文件名用）。</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>UTC ISO-8601 时间。</summary>
    [JsonPropertyName("ts")] public string Ts { get; init; } = string.Empty;

    /// <summary>事件类型：git_branch / git_commit / git_worktree_overlap / file_stale_write 等。</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>关联对象键（当前为仓库根路径或文件绝对路径）。</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    /// <summary>变更前的值。</summary>
    [JsonPropertyName("oldValue")] public string? OldValue { get; init; }

    /// <summary>变更后的值。</summary>
    [JsonPropertyName("newValue")] public string NewValue { get; init; } = string.Empty;

    /// <summary>严重度：info / warn / critical（旧事件默认 info）。</summary>
    [JsonPropertyName("severity")] public string Severity { get; init; } = "info";

    /// <summary>生产源：git / file / task / system。</summary>
    [JsonPropertyName("source")] public string Source { get; init; } = string.Empty;

    /// <summary>人类可读摘要（通知与提示共用）。</summary>
    [JsonPropertyName("summary")] public string Summary { get; init; } = string.Empty;

    /// <summary>关联文件列表（有界）。</summary>
    [JsonPropertyName("paths")] public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>证据文本（分支/提交/时间戳等）。</summary>
    [JsonPropertyName("evidence")] public string? Evidence { get; init; }

    /// <summary>规则路由结果：inbox / hint / notify_human / guard（旧事件为空，读取时视为 inbox）。</summary>
    [JsonPropertyName("action")] public string Action { get; init; } = string.Empty;
}

/// <summary>惰性收件箱摘要（jcc inbox）。</summary>
public sealed record EnvironmentInboxSummary {
    /// <summary>未读事件总数（可能大于 Events 展示条数）。</summary>
    [JsonPropertyName("unread")] public int Unread { get; init; }

    /// <summary>全部事件数。</summary>
    [JsonPropertyName("total")] public int Total { get; init; }

    /// <summary>本次展示的事件（按时间升序，受 limit 限制）。</summary>
    [JsonPropertyName("events")] public IReadOnlyList<EnvironmentEvent> Events { get; init; } = [];
}

/// <summary>某个 git 仓库最近一次观测到的快照。</summary>
public sealed record GitEnvironmentSnapshot {
    /// <summary>仓库根路径。</summary>
    [JsonPropertyName("root")] public string Root { get; init; } = string.Empty;

    /// <summary>当前分支名（detached 时为 detached）。</summary>
    [JsonPropertyName("branch")] public string Branch { get; init; } = string.Empty;

    /// <summary>HEAD 指向的 commit SHA（解析失败时为引用名）。</summary>
    [JsonPropertyName("head")] public string Head { get; init; } = string.Empty;
}

/// <summary>可选的 SMTP 发信配置（{JccDirectory}/environment/email-channel.json）。</summary>
public sealed record EmailChannelConfig {
    /// <summary>是否启用 SMTP 发信；未启用时仅写 .eml 到 outbox。</summary>
    [JsonPropertyName("enabled")] public bool Enabled { get; init; }

    /// <summary>SMTP 主机。</summary>
    [JsonPropertyName("smtpHost")] public string SmtpHost { get; init; } = string.Empty;

    /// <summary>SMTP 端口（默认 587）。</summary>
    [JsonPropertyName("smtpPort")] public int SmtpPort { get; init; } = 587;

    /// <summary>是否启用 SSL（默认 true）。</summary>
    [JsonPropertyName("useSsl")] public bool UseSsl { get; init; } = true;

    /// <summary>发件人地址。</summary>
    [JsonPropertyName("from")] public string From { get; init; } = "jcc@localhost";

    /// <summary>收件人地址（逗号或分号分隔）。</summary>
    [JsonPropertyName("to")] public string To { get; init; } = string.Empty;

    /// <summary>SMTP 用户名（可空）。</summary>
    [JsonPropertyName("username")] public string Username { get; init; } = string.Empty;

    /// <summary>SMTP 密码（可空；该文件含凭据，请自行限制权限）。</summary>
    [JsonPropertyName("password")] public string Password { get; init; } = string.Empty;
}

/// <summary>人工通知冷却状态（key 哈希 → 最近发送 unix 秒）。</summary>
public sealed record RuntimeNotifyState {
    /// <summary>最近发送时间映射。</summary>
    [JsonPropertyName("lastSent")] public Dictionary<string, long> LastSent { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>跨分支/worktree 重叠快照（label → 重叠路径签名，用于去重）。</summary>
public sealed record GitOverlapSnapshot {
    /// <summary>各候选分支/worktree 上次报告的重叠签名。</summary>
    [JsonPropertyName("overlaps")] public Dictionary<string, string> Overlaps { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>事件/收件箱/快照的 NativeAOT JSON 上下文。</summary>
[JsonSerializable(typeof(EnvironmentEvent))]
[JsonSerializable(typeof(List<EnvironmentEvent>))]
[JsonSerializable(typeof(EnvironmentInboxSummary))]
[JsonSerializable(typeof(GitEnvironmentSnapshot))]
[JsonSerializable(typeof(EmailChannelConfig))]
[JsonSerializable(typeof(RuntimeNotifyState))]
[JsonSerializable(typeof(GitOverlapSnapshot))]
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
public sealed partial class EnvironmentInboxJsonContext : JsonSerializerContext;

/// <summary>环境事件日志 + 未读游标（DSG071）。</summary>
public sealed class EnvironmentEventLog {
    private static readonly Lazy<EnvironmentEventLog> s_default = new(static () =>
        new EnvironmentEventLog(
            Path.Combine(AppDataPaths.Default.JccDirectory, "environment"),
            FileSystemFactory.Create()));
    private readonly IFileSystem _fs;

    /// <summary>状态目录。</summary>
    public string DirectoryPath { get; }

    /// <summary>按目录与文件系统抽象创建实例。</summary>
    public EnvironmentEventLog(string directoryPath, IFileSystem fileSystem) {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(fileSystem);
        DirectoryPath = directoryPath;
        _fs = fileSystem;
    }

    /// <summary>默认实例（~/.jcc/environment）。</summary>
    public static EnvironmentEventLog Default => s_default.Value;

    /// <summary>事件文件路径。</summary>
    public string EventsPath => Path.Combine(DirectoryPath, "env-events.jsonl");

    /// <summary>游标文件路径（记录已读事件条数）。</summary>
    public string CursorPath => Path.Combine(DirectoryPath, "env-events.cursor");

    /// <summary>追加一条环境事件；失败不抛出。</summary>
    public void Append(EnvironmentEvent evt) {
        try {
            _fs.CreateDirectory(DirectoryPath);
            var json = RelaxedJsonSerializer.Serialize(evt, EnvironmentInboxJsonContext.Default);
            _fs.AppendAllText(EventsPath, json + Environment.NewLine).AsTask().GetAwaiter().GetResult();
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] append failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>读取全部事件（按追加顺序返回副本）。</summary>
    public IReadOnlyList<EnvironmentEvent> ReadAllEvents() => ReadAll();

    /// <summary>读取未读摘要（不修改游标）；<paramref name="kind"/> 非空时只统计/展示该类型。</summary>
    public EnvironmentInboxSummary ReadInbox(int limit, string? kind = null) {
        var all = ReadAll();
        var cursor = Math.Clamp(ReadCursor(), 0, all.Count);
        var filteredAll = string.IsNullOrWhiteSpace(kind)
            ? all
            : all.Where(e => string.Equals(e.Kind, kind, StringComparison.Ordinal)).ToList();
        var unread = all.Skip(cursor);
        var filteredUnread = string.IsNullOrWhiteSpace(kind)
            ? unread.ToList()
            : unread.Where(e => string.Equals(e.Kind, kind, StringComparison.Ordinal)).ToList();
        return new EnvironmentInboxSummary {
            Unread = filteredUnread.Count,
            Total = filteredAll.Count,
            Events = limit <= 0 ? [] : filteredUnread.Take(limit).ToList(),
        };
    }

    /// <summary>推进游标到当前全部事件（标记已读）。</summary>
    public void MarkRead() {
        try {
            var count = ReadAll().Count;
            _fs.CreateDirectory(DirectoryPath);
            _fs.WriteAllText(CursorPath, count.ToString(CultureInfo.InvariantCulture)).AsTask().GetAwaiter().GetResult();
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] mark-read failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private List<EnvironmentEvent> ReadAll() {
        var result = new List<EnvironmentEvent>();
        try {
            if (!_fs.FileExists(EventsPath)) return result;
            foreach (var line in _fs.ReadAllLines(EventsPath)) {
                var trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                try {
                    var evt = RelaxedJsonSerializer.Deserialize(trimmed, EnvironmentInboxJsonContext.Default.EnvironmentEvent);
                    if (evt is not null) result.Add(evt);
                } catch (JsonException ex) {
                    Diag.WriteLine($"[ENV-INBOX] skip malformed event: {ex.Message}");
                }
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] read failed: {ex.GetType().Name}: {ex.Message}");
        }
        return result;
    }

    private int ReadCursor() {
        try {
            if (!_fs.FileExists(CursorPath)) return 0;
            var raw = _fs.ReadAllText(CursorPath).AsTask().GetAwaiter().GetResult().Trim();
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : 0;
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] cursor read failed: {ex.GetType().Name}: {ex.Message}");
            return 0;
        }
    }
}

/// <summary>环境事件惰性渲染（XML 摘要）。</summary>
public static class EnvironmentInboxFormatter {
    /// <summary>渲染为紧凑 XML。</summary>
    public static string RenderXml(EnvironmentInboxSummary summary) {
        var builder = new StringBuilder();
        builder.Append("<environment_inbox unread=\"").Append(summary.Unread)
            .Append("\" total=\"").Append(summary.Total).AppendLine("\">");
        foreach (var evt in summary.Events) {
            builder.Append("  <event kind=\"").Append(Escape(evt.Kind))
                .Append("\" key=\"").Append(Escape(evt.Key))
                .Append("\" old=\"").Append(Escape(evt.OldValue ?? string.Empty))
                .Append("\" new=\"").Append(Escape(evt.NewValue))
                .Append("\" at=\"").Append(Escape(evt.Ts));
            if (!string.IsNullOrEmpty(evt.Severity))
                builder.Append("\" severity=\"").Append(Escape(evt.Severity));
            if (!string.IsNullOrEmpty(evt.Action))
                builder.Append("\" action=\"").Append(Escape(evt.Action));
            if (!string.IsNullOrEmpty(evt.Source))
                builder.Append("\" source=\"").Append(Escape(evt.Source));
            if (!string.IsNullOrEmpty(evt.Summary))
                builder.Append("\" summary=\"").Append(Escape(evt.Summary));
            if (evt.Paths.Count > 0)
                builder.Append("\" paths=\"").Append(Escape(string.Join(",", evt.Paths)));
            if (!string.IsNullOrEmpty(evt.Evidence))
                builder.Append("\" evidence=\"").Append(Escape(evt.Evidence));
            builder.AppendLine("\" />");
        }
        builder.Append("</environment_inbox>");
        return builder.ToString();
    }

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;
}