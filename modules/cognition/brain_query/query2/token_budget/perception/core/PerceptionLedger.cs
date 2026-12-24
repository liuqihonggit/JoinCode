namespace Core.Query.Perception;

/// <summary>感知台账 NativeAOT JSON 上下文（DSG078）。</summary>
[JsonSerializable(typeof(PerceptionLedgerEntry))]
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
public sealed partial class PerceptionLedgerJsonContext : JsonSerializerContext;

/// <summary>
/// 感知台账（DSG078）— 每查询独立 JSONL 文件，单写者顺序追加，无共享写状态；
/// 目录 <c>{JccDirectory}/perception/ledger/&lt;session&gt;/&lt;query&gt;.jsonl</c>，按 sessionId/queryId 可聚合。
/// 写入失败只写诊断日志，不得阻断主任务。
/// </summary>
public sealed class PerceptionLedger : IPerceptionLedger {
    private readonly IFileSystem _fs;
    private readonly string _sessionId;
    private readonly string _queryId;

    /// <summary>台账根目录。</summary>
    public string DirectoryPath { get; }

    /// <summary>当前查询台账文件路径。</summary>
    public string FilePath { get; }

    /// <summary>按根目录、会话与查询创建台账。</summary>
    /// <param name="directoryPath">台账根目录（测试可注入临时目录）。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="queryId">查询 ID。</param>
    public PerceptionLedger(string directoryPath, IFileSystem fileSystem, SessionId? sessionId, QueryId queryId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(fileSystem);
        if (queryId is null || queryId.IsEmpty) throw new ArgumentException("QueryId 不能为空或空白。", nameof(queryId));
        _fs = fileSystem;
        _sessionId = SanitizeSegment(sessionId?.Value, "default");
        _queryId = SanitizeSegment(queryId.Value, Guid.NewGuid().ToString("N")[..12]);
        DirectoryPath = directoryPath;
        FilePath = Path.Combine(directoryPath, _sessionId, _queryId + ".jsonl");
    }

    /// <summary>默认台账（<c>{JccDirectory}/perception/ledger</c>）。</summary>
    public static PerceptionLedger CreateDefault(SessionId? sessionId, QueryId queryId) =>
        new(Path.Combine(AppDataPaths.Default.JccDirectory, "perception", "ledger"), FileSystemFactory.Create(), sessionId, queryId);

    /// <inheritdoc />
    public void Append(PerceptionLedgerEntry entry) {
        ArgumentNullException.ThrowIfNull(entry);
        try {
            var normalized = entry with {
                Timestamp = string.IsNullOrWhiteSpace(entry.Timestamp)
                    ? DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
                    : entry.Timestamp,
                SessionId = entry.SessionId.IsEmpty ? SessionId.From(_sessionId) : entry.SessionId,
                QueryId = entry.QueryId.IsEmpty ? QueryId.From(_queryId) : entry.QueryId,
            };
            var json = RelaxedJsonSerializer.Serialize(normalized, PerceptionLedgerJsonContext.Default);
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) _fs.CreateDirectory(directory);
            _fs.AppendAllText(FilePath, json + Environment.NewLine).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 感知台账同步追加契约: IPerceptionLedger.Append 为同步接口，失败不阻断主任务
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-LEDGER] append failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>读取台账根目录下全部记录（供报表/真机验收使用；坏行跳过并告警）。</summary>
    /// <param name="directoryPath">台账根目录。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    public static IReadOnlyList<PerceptionLedgerEntry> ReadAll(string directoryPath, IFileSystem fileSystem) {
        var result = new List<PerceptionLedgerEntry>();
        try {
            if (!fileSystem.DirectoryExists(directoryPath)) return result;
            foreach (var file in fileSystem.GetFiles(directoryPath, "*.jsonl", SearchOption.AllDirectories)) {
                foreach (var line in fileSystem.ReadAllLines(file)) {
                    var trimmed = line.Trim();
                    if (trimmed.Length == 0) continue;
                    try {
                        if (RelaxedJsonSerializer.Deserialize(trimmed, PerceptionLedgerJsonContext.Default.PerceptionLedgerEntry) is { } entry)
                            result.Add(entry);
                    } catch (JsonException ex) {
                        Diag.WriteLine($"[PERCEPTION-LEDGER] skip malformed line in {Path.GetFileName(file)}: {ex.Message}");
                    }
                }
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-LEDGER] read failed: {ex.GetType().Name}: {ex.Message}");
        }
        return result;
    }

    private static string SanitizeSegment(string? value, string fallback) {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var chars = value.Trim().Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        var text = new string(chars).Trim('_');
        return text.Length == 0 ? fallback : text[..Math.Min(text.Length, 48)];
    }
}