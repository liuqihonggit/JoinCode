namespace Infrastructure.Diagnostics;

/// <summary>环境变更事件（DSG071）— append-only，供惰性收件箱按需读取。</summary>
public sealed record EnvironmentEvent {
    /// <summary>UTC ISO-8601 时间。</summary>
    [JsonPropertyName("ts")] public string Ts { get; init; } = string.Empty;

    /// <summary>事件类型：git_branch / git_commit。</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>关联对象键（当前为仓库根路径）。</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    /// <summary>变更前的值。</summary>
    [JsonPropertyName("oldValue")] public string? OldValue { get; init; }

    /// <summary>变更后的值。</summary>
    [JsonPropertyName("newValue")] public string NewValue { get; init; } = string.Empty;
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

/// <summary>环境事件/收件箱/快照的 NativeAOT JSON 上下文。</summary>
[JsonSerializable(typeof(EnvironmentEvent))]
[JsonSerializable(typeof(List<EnvironmentEvent>))]
[JsonSerializable(typeof(EnvironmentInboxSummary))]
[JsonSerializable(typeof(GitEnvironmentSnapshot))]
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

    /// <summary>读取未读摘要（不修改游标）。</summary>
    public EnvironmentInboxSummary ReadInbox(int limit) {
        var all = ReadAll();
        var cursor = Math.Clamp(ReadCursor(), 0, all.Count);
        var unread = all.Skip(cursor).ToList();
        return new EnvironmentInboxSummary {
            Unread = unread.Count,
            Total = all.Count,
            Events = limit <= 0 ? [] : unread.Take(limit).ToList(),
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
                .Append("\" at=\"").Append(Escape(evt.Ts)).AppendLine("\" />");
        }
        builder.Append("</environment_inbox>");
        return builder.ToString();
    }

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;
}