namespace Core.Context.Compact;

/// <summary>上下文地图折叠台账 DTO（DSG084）。</summary>
internal sealed class ContextMapLedgerEntry {
    /// <summary>本次进程运行标识。</summary>
    public CompactRunId RunId { get; set; } = CompactRunId.Empty;
    /// <summary>实验臂（Legacy/Shadow/MapFold/MapFoldNoRetrieval）。</summary>
    public string Arm { get; set; } = string.Empty;
    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; set; } = SessionId.Empty;
    /// <summary>触发方式（manual/auto/reactive）。</summary>
    public string Trigger { get; set; } = string.Empty;
    /// <summary>最终状态（shadow_recorded/window_switched/fallback_legacy）。</summary>
    public string State { get; set; } = string.Empty;
    /// <summary>chunk 节点数。</summary>
    public int ChunkCount { get; set; }
    /// <summary>根节点标识。</summary>
    public RootMapId RootMapId { get; set; } = RootMapId.Empty;
    /// <summary>兼容字段：档案标识（无独立 fold 档案时为空）。</summary>
    public ArchiveId ArchiveId { get; set; } = ArchiveId.Empty;
    /// <summary>是否注入了 map 指针。</summary>
    public bool PointerInjected { get; set; }
    /// <summary>recall_map 调用次数（检索工具回填）。</summary>
    public int RecallCalls { get; set; }
    /// <summary>recall_map 命中次数（检索工具回填）。</summary>
    public int RecallHits { get; set; }
    /// <summary>回退/影子原因（成功为空）。</summary>
    public string FallbackReason { get; set; } = string.Empty;
    /// <summary>本次折叠耗时（毫秒）。</summary>
    public long ElapsedMs { get; set; }
    /// <summary>记录时间（UTC ISO-8601）。</summary>
    public string Timestamp { get; set; } = string.Empty;
}

/// <summary>上下文地图台账 NativeAOT JSON 上下文。</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ContextMapLedgerEntry))]
internal sealed partial class ContextMapLedgerJsonContext : JsonSerializerContext;

/// <summary>
/// 上下文地图折叠台账 — 每次折叠追加一条 JSONL 到 <c>{cwd}/.xxx/logs/context-map/ledger.jsonl</c>；
/// 交接文档另存同目录 <c>map-handoff-{sessionId}.md</c>。写失败只告警不阻断。
/// </summary>
internal sealed class ContextMapLedger {
    private readonly IFileSystem _fileSystem;
    private readonly string _directory;

    /// <summary>按当前工作目录构造台账位置。</summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    public ContextMapLedger(IFileSystem fileSystem) {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _directory = Path.Combine(_fileSystem.GetCurrentDirectory(), ".xxx", "logs", "context-map");
    }

    /// <summary>追加一条台账记录；异常只写诊断日志。</summary>
    /// <param name="entry">台账记录。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>写入任务。</returns>
    public async Task AppendAsync(ContextMapLedgerEntry entry, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(entry);
        try {
            _fileSystem.CreateDirectory(_directory);
            var json = JsonSerializer.Serialize(entry, ContextMapLedgerJsonContext.Default.ContextMapLedgerEntry);
            await _fileSystem.AppendAllTextAsync(Path.Combine(_directory, "ledger.jsonl"), json + Environment.NewLine, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            Diag.WriteLine($"[CTX-MAP] 台账写入失败（不影响压缩）: {ex.GetType().Name}: {ex.Message}");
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
            var safe = Sanitize(sessionId.Value);
            var path = Path.Combine(_directory, $"map-handoff-{safe}.md");
            await _fileSystem.WriteAllTextAsync(path, document, cancellationToken).ConfigureAwait(false);
            return path;
        } catch (Exception ex) {
            Diag.WriteLine($"[CTX-MAP] 交接文档落盘失败（不影响压缩）: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static string Sanitize(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return "default";
        var chars = value.Trim().Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return new string(chars);
    }
}
