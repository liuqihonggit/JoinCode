namespace Core.Context.Compact;

/// <summary>上下文交接受验台账 DTO（DSG082 §5.5）。</summary>
internal sealed class ContextHandoffLedgerEntry {
    /// <summary>本次进程运行标识（一臂一进程）。</summary>
    public CompactRunId RunId { get; set; } = CompactRunId.Empty;
    /// <summary>实验臂（A/B/C/D）。</summary>
    public string Arm { get; set; } = string.Empty;
    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; set; } = SessionId.Empty;
    /// <summary>模式（legacy/shadow/handoff/handoff_no_archive）。</summary>
    public string Mode { get; set; } = string.Empty;
    /// <summary>触发时的上下文占用 token。</summary>
    public int TriggerTokens { get; set; }
    /// <summary>交接文档估算 token 数。</summary>
    public int CheckpointTokens { get; set; }
    /// <summary>交接文档完整字段数（0-8）。</summary>
    public int CheckpointFieldsComplete { get; set; }
    /// <summary>旧消息档案标识（未存档为空）。</summary>
    public ArchiveId ArchiveId { get; set; } = ArchiveId.Empty;
    /// <summary>切换结果（shadow_recorded/fallback_legacy/window_switched 等）。</summary>
    public string SwitchResult { get; set; } = string.Empty;
    /// <summary>回退原因（成功为空）。</summary>
    public string FallbackReason { get; set; } = string.Empty;
    /// <summary>本次交接耗时（毫秒）。</summary>
    public long ElapsedMs { get; set; }
    /// <summary>记录时间（UTC ISO-8601）。</summary>
    public string Timestamp { get; set; } = string.Empty;
}

/// <summary>上下文交接台账 NativeAOT JSON 上下文（DSG082）。</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ContextHandoffLedgerEntry))]
internal sealed partial class ContextHandoffLedgerJsonContext : JsonSerializerContext;

/// <summary>
/// 上下文交接台账 — 每次交接追加一条 JSONL，落盘 <c>{cwd}/.xxx/logs/context-handoff/ledger.jsonl</c>；
/// 交接文档落盘同目录 <c>handoff-{sessionId}.md</c>。写入失败只告警，不影响压缩（DSG082 §5.5）。
/// </summary>
internal sealed class ContextHandoffLedger {
    private readonly IFileSystem _fileSystem;
    private readonly string _directory;

    /// <summary>台账目录。</summary>
    public string Directory => _directory;

    /// <summary>台账文件路径。</summary>
    public string LedgerPath => Path.Combine(_directory, "ledger.jsonl");

    /// <summary>按当前工作目录构造台账位置。</summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    public ContextHandoffLedger(IFileSystem fileSystem) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _directory = Path.Combine(_fileSystem.GetCurrentDirectory(), ".xxx", "logs", "context-handoff");
    }

    /// <summary>追加一条台账记录；异常只写诊断日志。</summary>
    /// <param name="entry">台账记录。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task AppendAsync(ContextHandoffLedgerEntry entry, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(entry);
        try {
            _fileSystem.CreateDirectory(_directory);
            var json = JsonSerializer.Serialize(entry, ContextHandoffLedgerJsonContext.Default.ContextHandoffLedgerEntry);
            await _fileSystem.AppendAllTextAsync(LedgerPath, json + Environment.NewLine, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            Diag.WriteLine($"[CTX-HANDOFF] 台账写入失败（不影响压缩）: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>落盘交接文档；异常只写诊断日志。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="document">交接文档原文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>写入成功返回文件路径，否则 null。</returns>
    public async Task<string?> SaveDocumentAsync(SessionId sessionId, string document, CancellationToken cancellationToken = default) {
        try {
            _fileSystem.CreateDirectory(_directory);
            var safeSession = Sanitize(sessionId.Value);
            var path = Path.Combine(_directory, $"handoff-{safeSession}.md");
            await _fileSystem.WriteAllTextAsync(path, document, cancellationToken).ConfigureAwait(false);
            return path;
        } catch (Exception ex) {
            Diag.WriteLine($"[CTX-HANDOFF] 交接文档落盘失败（不影响压缩）: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static string Sanitize(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return "default";
        var chars = value.Trim().Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return new string(chars);
    }
}
