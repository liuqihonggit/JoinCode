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

/// <summary>未读游标状态 — total 为全局已读条数；kinds 为按事件类型单独标记已读的条数（DSG072 修复按 kind 标记已读误清其他类型）。</summary>
public sealed record EnvironmentInboxCursor {
    /// <summary>全局已读事件条数（MarkRead 无 kind 时推进到全部）。</summary>
    [JsonPropertyName("total")] public int Total { get; init; }

    /// <summary>按 kind 已读条数（该 kind 自身事件序号）。</summary>
    [JsonPropertyName("kinds")] public Dictionary<string, int> Kinds { get; init; } = new(StringComparer.Ordinal);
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
[JsonSerializable(typeof(EnvironmentInboxCursor))]
[JsonSerializable(typeof(GitEnvironmentSnapshot))]
[JsonSerializable(typeof(EmailChannelConfig))]
[JsonSerializable(typeof(RuntimeNotifyState))]
[JsonSerializable(typeof(GitOverlapSnapshot))]
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
public sealed partial class EnvironmentInboxJsonContext : JsonSerializerContext;

/// <summary>环境事件日志 + 未读游标（DSG071）— 追加写入、超限压缩保留最新一半、支持按字节偏移增量读取。</summary>
public sealed class EnvironmentEventLog {
    private static readonly Lazy<EnvironmentEventLog> s_default = new(static () =>
        new EnvironmentEventLog(
            Path.Combine(AppDataPaths.Default.JccDirectory, "environment"),
            FileSystemFactory.Create()));
    private readonly IFileSystem _fs;
    private readonly long? _maxLogBytesOverride;

    /// <summary>状态目录。</summary>
    public string DirectoryPath { get; }

    /// <summary>按目录与文件系统抽象创建实例。</summary>
    /// <param name="directoryPath">状态目录。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="maxLogBytes">可选的日志字节上限（测试用；为空时读取 EnvironmentInbox.MaxLogBytes）。</param>
    public EnvironmentEventLog(string directoryPath, IFileSystem fileSystem, long? maxLogBytes = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(fileSystem);
        DirectoryPath = directoryPath;
        _fs = fileSystem;
        _maxLogBytesOverride = maxLogBytes is > 0 ? maxLogBytes : null;
    }

    /// <summary>默认实例（~/.jcc/environment）。</summary>
    public static EnvironmentEventLog Default => s_default.Value;

    /// <summary>事件文件路径。</summary>
    public string EventsPath => Path.Combine(DirectoryPath, "env-events.jsonl");

    /// <summary>游标文件路径（记录已读事件条数）。</summary>
    public string CursorPath => Path.Combine(DirectoryPath, "env-events.cursor");

    /// <summary>日志代际标记路径（每次压缩后更新，供增量读取方识别文件已被重写）。</summary>
    public string GenerationPath => Path.Combine(DirectoryPath, "env-events.gen");

    /// <summary>日志保留上限（字节，来自 EnvironmentInbox.MaxLogBytes）；超出后压缩保留最新一半。</summary>
    public static long MaxLogBytes =>
        Math.Clamp(FeatureFlagCatalog.GetLong("EnvironmentInbox.MaxLogBytes"), 64 * 1024, 64 * 1024 * 1024);

    private long LogLimit => _maxLogBytesOverride ?? MaxLogBytes;

    /// <summary>
    /// 追加一条环境事件；失败不抛出。追加与超限压缩在同一把跨进程租约内完成（避免并发追加与压缩互相覆盖），
    /// 超过保留上限时压缩保留最新一半。
    /// </summary>
    public void Append(EnvironmentEvent evt) {
        try {
            var normalized = NormalizeForLog(evt);
            var json = RelaxedJsonSerializer.Serialize(normalized, EnvironmentInboxJsonContext.Default);
            _fs.CreateDirectory(DirectoryPath);
            var gate = TryAcquireGate(EventsPath);
            try {
                _fs.AppendAllText(EventsPath, json + Environment.NewLine).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 事件日志同步契约: Append 由工具调用同步路径调用，写入不改变调用链
                if (_fs.GetFileLength(EventsPath) > LogLimit) CompactCore();
            } finally {
                ReleaseGate(gate);
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] append failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>读取全部事件（按追加顺序返回副本）。</summary>
    public IReadOnlyList<EnvironmentEvent> ReadAllEvents() => ReadAll();

    /// <summary>当前事件文件字节长度（作为增量读取的基线偏移）；读取失败返回 0。</summary>
    public long CurrentByteLength() {
        try {
            return _fs.FileExists(EventsPath) ? _fs.GetFileLength(EventsPath) : 0;
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] length read failed: {ex.GetType().Name}: {ex.Message}");
            return 0;
        }
    }

    /// <summary>读取日志代际标记（压缩重写后变化）；无标记返回空串。</summary>
    public string ReadGeneration() {
        try {
            if (!_fs.FileExists(GenerationPath)) return string.Empty;
            return _fs.ReadAllText(GenerationPath).AsTask().GetAwaiter().GetResult().Trim();  // style-allow: sync-block — 同步读取契约: ReadGeneration 被感知源同步 Collect 调用
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] generation read failed: {ex.GetType().Name}: {ex.Message}");
            return string.Empty;
        }
    }

    /// <summary>尝试读取事件文件最后一条完整事件的事件 ID（作为增量感知源压缩重置时的锚点）。</summary>
    public bool TryGetCurrentLastEventId(out string eventId) {
        eventId = string.Empty;
        try {
            if (!_fs.FileExists(EventsPath)) return false;
            using var stream = _fs.OpenRead(EventsPath);
            var length = stream.Length;
            if (length == 0) return false;
            var tailBytes = Math.Max(512, FeatureFlagCatalog.GetInt("EnvironmentInbox.TailReadBytes"));
            var take = (int)Math.Min(length, tailBytes);
            stream.Seek(length - take, SeekOrigin.Begin);
            var buffer = new byte[take];
            var read = 0;
            while (read < take) {
                var n = stream.Read(buffer, read, take - read);
                if (n <= 0) break;
                read += n;
            }
            // 去掉文件末尾换行，再定位最后一条完整行的起点
            var end = read - 1;
            while (end >= 0 && (buffer[end] == (byte)'\n' || buffer[end] == (byte)'\r')) end--;
            if (end < 0) return false;
            var start = Array.LastIndexOf(buffer, (byte)'\n', end);
            if (start < 0 && take < length) return false; // 尾行超过窗口，交给已见集合兜底
            var lineStart = start + 1;
            var lineLen = end - lineStart + 1;
            if (lineLen <= 0) return false;
            var id = TryParseEvent(Encoding.UTF8.GetString(buffer, lineStart, lineLen).Trim())?.Id;
            if (string.IsNullOrEmpty(id)) return false;
            eventId = id;
            return true;
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] tail id read failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 从字节偏移增量读取新增完整行（供感知源按 step 轮询，避免每步全量解析整个文件）。
    /// 文件被压缩/截断导致偏移越界时自动从头读取；末尾不完整行不消费，留待下次。
    /// </summary>
    public IReadOnlyList<EnvironmentEvent> ReadSince(long byteOffset, out long nextByteOffset) {
        nextByteOffset = byteOffset < 0 ? 0 : byteOffset;
        var result = new List<EnvironmentEvent>();
        try {
            if (!_fs.FileExists(EventsPath)) {
                nextByteOffset = 0;
                return result;
            }
            using var stream = _fs.OpenRead(EventsPath);
            var length = stream.Length;
            if (nextByteOffset > length) nextByteOffset = 0;
            if (nextByteOffset == length) return result;
            stream.Seek(nextByteOffset, SeekOrigin.Begin);
            var remaining = new byte[length - nextByteOffset];
            var read = 0;
            while (read < remaining.Length) {
                var n = stream.Read(remaining, read, remaining.Length - read);
                if (n <= 0) break;
                read += n;
            }
            if (read <= 0) return result;
            var lastNewline = Array.LastIndexOf(remaining, (byte)'\n', read - 1);
            if (lastNewline < 0) return result;
            var consumed = lastNewline + 1;
            var text = Encoding.UTF8.GetString(remaining, 0, consumed);
            foreach (var rawLine in text.Split('\n')) {
                var trimmed = rawLine.Trim();
                if (trimmed.Length == 0) continue;
                var evt = TryParseEvent(trimmed);
                if (evt is not null) result.Add(evt);
            }
            nextByteOffset += consumed;
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] incremental read failed: {ex.GetType().Name}: {ex.Message}");
        }
        return result;
    }

    /// <summary>读取未读摘要（不修改游标）；<paramref name="kind"/> 非空时只统计/展示该类型。</summary>
    public EnvironmentInboxSummary ReadInbox(int limit, string? kind = null) {
        var all = ReadAll();
        var cursor = ReadCursorState();
        var totalRead = Math.Clamp(cursor.Total, 0, all.Count);
        if (string.IsNullOrWhiteSpace(kind)) {
            var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
            var unread = new List<EnvironmentEvent>();
            for (var i = 0; i < all.Count; i++) {
                var evt = all[i];
                var ordinal = ordinals.TryGetValue(evt.Kind, out var seen) ? seen : 0;
                ordinals[evt.Kind] = ordinal + 1;
                var readByKind = cursor.Kinds.TryGetValue(evt.Kind, out var kindCursorValue) && ordinal < kindCursorValue;
                if (i >= totalRead && !readByKind) unread.Add(evt);
            }
            return new EnvironmentInboxSummary {
                Unread = unread.Count,
                Total = all.Count,
                Events = limit <= 0 ? [] : unread.Take(limit).ToList(),
            };
        }
        var kindAll = all.Where(e => string.Equals(e.Kind, kind, StringComparison.Ordinal)).ToList();
        var readByTotal = all.Take(totalRead).Count(e => string.Equals(e.Kind, kind, StringComparison.Ordinal));
        var kindReadCount = cursor.Kinds.TryGetValue(kind, out var kindCursorCount) ? Math.Clamp(kindCursorCount, 0, kindAll.Count) : 0;
        var kindUnread = kindAll.Skip(Math.Max(readByTotal, kindReadCount)).ToList();
        return new EnvironmentInboxSummary {
            Unread = kindUnread.Count,
            Total = kindAll.Count,
            Events = limit <= 0 ? [] : kindUnread.Take(limit).ToList(),
        };
    }

    /// <summary>推进已读游标：<paramref name="kind"/> 为空时全部标为已读，否则只标记该类型（不影响其他类型未读）。</summary>
    public void MarkRead(string? kind = null) {
        try {
            _fs.CreateDirectory(DirectoryPath);
            var gate = TryAcquireGate(CursorPath);
            try {
                var all = ReadAll();
                var state = ReadCursorState();
                EnvironmentInboxCursor next;
                if (string.IsNullOrWhiteSpace(kind)) {
                    next = new EnvironmentInboxCursor { Total = all.Count, Kinds = state.Kinds };
                } else {
                    var kinds = new Dictionary<string, int>(state.Kinds, StringComparer.Ordinal) {
                        [kind] = all.Count(e => string.Equals(e.Kind, kind, StringComparison.Ordinal)),
                    };
                    next = new EnvironmentInboxCursor { Total = state.Total, Kinds = kinds };
                }
                WriteCursorState(next);
            } finally {
                ReleaseGate(gate);
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] mark-read failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>调用方已持有 EventsPath 跨进程租约时执行压缩：临时文件 + 覆盖移动，保留最新一半事件。</summary>
    private void CompactCore() {
        var lines = _fs.ReadAllLines(EventsPath).Where(static l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (lines.Count <= 1) return;
        var keep = lines.Skip(lines.Count / 2).ToList();
        var tempPath = EventsPath + ".compact";
        _fs.WriteAllText(tempPath, string.Join(Environment.NewLine, keep) + Environment.NewLine).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步压缩契约: CompactCore 在 Append 租约内同步重写临时文件
        _fs.MoveFile(tempPath, EventsPath, overwrite: true);
        _fs.WriteAllText(GenerationPath, Guid.NewGuid().ToString("N")).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步压缩契约: 代际标记与压缩文件同租约同步落盘
        Diag.WriteLine($"[ENV-INBOX] compacted events {lines.Count}->{keep.Count}");
    }

    private static EnvironmentEvent NormalizeForLog(EnvironmentEvent evt) {
        var needsId = string.IsNullOrWhiteSpace(evt.Id);
        var needsTs = string.IsNullOrWhiteSpace(evt.Ts);
        if (!needsId && !needsTs) return evt;
        return evt with {
            Id = needsId ? Guid.NewGuid().ToString("N")[..12] : evt.Id,
            Ts = needsTs ? DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) : evt.Ts,
        };
    }

    private NamedMutexMailboxLock? TryAcquireGate(string keyPath) {
        try {
            return NamedMutexMailboxLock.AcquireAsync(keyPath, RuntimeEventSettings.InboxLockTimeout, CancellationToken.None, fs: _fs)
                .GetAwaiter().GetResult();  // style-allow: sync-block — 同步租约契约: Append/MarkRead 同步路径内等待跨进程锁
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] lock unavailable for {Path.GetFileName(keyPath)}: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static void ReleaseGate(NamedMutexMailboxLock? gate) {
        if (gate is null) return;
        try {
            gate.DisposeAsync().AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步释放契约: 同步 API 内等待异步锁释放
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] unlock failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private List<EnvironmentEvent> ReadAll() {
        var result = new List<EnvironmentEvent>();
        try {
            if (!_fs.FileExists(EventsPath)) return result;
            foreach (var line in _fs.ReadAllLines(EventsPath)) {
                var trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                var evt = TryParseEvent(trimmed);
                if (evt is not null) result.Add(evt);
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] read failed: {ex.GetType().Name}: {ex.Message}");
        }
        return result;
    }

    private static EnvironmentEvent? TryParseEvent(string line) {
        try {
            return RelaxedJsonSerializer.Deserialize(line, EnvironmentInboxJsonContext.Default.EnvironmentEvent);
        } catch (JsonException ex) {
            Diag.WriteLine($"[ENV-INBOX] skip malformed event: {ex.Message}");
            return null;
        }
    }

    private EnvironmentInboxCursor ReadCursorState() {
        try {
            if (!_fs.FileExists(CursorPath)) return new EnvironmentInboxCursor();
            var raw = _fs.ReadAllText(CursorPath).AsTask().GetAwaiter().GetResult().Trim();  // style-allow: sync-block — 同步读取契约: ReadCursorState 由 ReadInbox/MarkRead 同步调用
            if (raw.Length == 0) return new EnvironmentInboxCursor();
            if (raw[0] == '{')
                return RelaxedJsonSerializer.Deserialize(raw, EnvironmentInboxJsonContext.Default.EnvironmentInboxCursor) ?? new EnvironmentInboxCursor();
            // 旧格式：单个整数（全局已读条数）
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
                ? new EnvironmentInboxCursor { Total = value }
                : new EnvironmentInboxCursor();
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] cursor read failed: {ex.GetType().Name}: {ex.Message}");
            return new EnvironmentInboxCursor();
        }
    }

    private void WriteCursorState(EnvironmentInboxCursor state) {
        _fs.CreateDirectory(DirectoryPath);
        var json = RelaxedJsonSerializer.Serialize(state, EnvironmentInboxJsonContext.Default);
        _fs.WriteAllText(CursorPath, json).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步写入契约: WriteCursorState 在 MarkRead 同步路径内落盘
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
