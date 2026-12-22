namespace Infrastructure.Diagnostics;

/// <summary>
/// 工具 trace 目录的读写与保留策略（DSG071）。
/// <para>追加写失败绝不影响工具调用；读取按天文件从新到旧回溯，返回时间升序的最近记录。</para>
/// </summary>
public sealed class ToolTraceStore {
    private static readonly Lazy<ToolTraceStore> s_default = new(static () =>
        new ToolTraceStore(Path.Combine(AppDataPaths.Default.JccDirectory, "traces"), FileSystemFactory.Create()));
    private static int s_lastCleanupDay = -1;
    private readonly IFileSystem _fs;

    /// <summary>trace 目录绝对路径。</summary>
    public string DirectoryPath { get; }

    /// <summary>按目录与文件系统抽象创建存储实例（测试用 InMemoryFileSystem，生产用 <see cref="Default"/>）。</summary>
    public ToolTraceStore(string directoryPath, IFileSystem fileSystem) {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(fileSystem);
        DirectoryPath = directoryPath;
        _fs = fileSystem;
    }

    /// <summary>默认存储目录：<c>{JccDirectory}/traces</c>。</summary>
    public static ToolTraceStore Default => s_default.Value;

    /// <summary>追加一条 trace 记录；失败只写调试日志，不抛出。</summary>
    public void Write(ToolTraceRecord record) {
        try {
            _fs.CreateDirectory(DirectoryPath);
            var now = DateTime.UtcNow;
            var day = DateOnly.FromDateTime(now).DayNumber;
            var previousDay = Volatile.Read(ref s_lastCleanupDay);
            if (previousDay != day
                && Interlocked.CompareExchange(ref s_lastCleanupDay, day, previousDay) == previousDay) {
                CleanupExpired(now);
            }
            var file = FileForDate(now);
            var json = RelaxedJsonSerializer.Serialize(record, ToolTraceJsonContext.Default);
            _fs.AppendAllText(file, json + Environment.NewLine).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — trace 同步写入契约: Write 由工具执行同步回调调用，失败不阻断工具
        } catch (Exception ex) {
            Diag.WriteLine($"[TOOL-TRACE] write failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>按保留天数清理本目录下的旧 trace 文件（只删符合命名约定的分文件）。</summary>
    public void CleanupExpired(DateTime utcNow) {
        var days = Math.Max(1, FeatureFlagCatalog.GetInt("ToolTrace.RetentionDays"));
        var cutoff = utcNow.Date.AddDays(-days);
        try {
            if (!_fs.DirectoryExists(DirectoryPath)) return;
            foreach (var file in _fs.EnumerateFiles(DirectoryPath, "tool-trace-*.jsonl", SearchOption.TopDirectoryOnly)) {
                var name = Path.GetFileNameWithoutExtension(file);
                var datePart = name.StartsWith("tool-trace-", StringComparison.Ordinal) ? name["tool-trace-".Length..] : string.Empty;
                if (!DateTime.TryParseExact(datePart, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    continue;
                if (date.Date < cutoff) {
                    try { _fs.DeleteFile(file); }
                    catch (Exception ex) { Diag.WriteLine($"[TOOL-TRACE] cleanup skip {file}: {ex.Message}"); }
                }
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[TOOL-TRACE] cleanup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>读取最近 <paramref name="limit"/> 条记录，按时间升序返回。</summary>
    public IReadOnlyList<ToolTraceRecord> ReadRecent(int limit) {
        if (limit <= 0 || !_fs.DirectoryExists(DirectoryPath)) return [];
        var collected = new List<ToolTraceRecord>(Math.Min(limit, 512));
        try {
            var files = _fs.EnumerateFiles(DirectoryPath, "tool-trace-*.jsonl", SearchOption.TopDirectoryOnly)
                .OrderByDescending(static f => f, StringComparer.Ordinal);
            foreach (var file in files) {
                if (collected.Count >= limit) break;
                string[] lines;
                try { lines = _fs.ReadAllLines(file); }
                catch (Exception ex) {
                    Diag.WriteLine($"[TOOL-TRACE] read skip {file}: {ex.Message}");
                    continue;
                }
                for (var i = lines.Length - 1; i >= 0 && collected.Count < limit; i--) {
                    var line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    try {
                        var record = RelaxedJsonSerializer.Deserialize(line, ToolTraceJsonContext.Default.ToolTraceRecord);
                        if (record is not null) collected.Add(record);
                    } catch (JsonException ex) {
                        Diag.WriteLine($"[TOOL-TRACE] skip malformed line in {file}: {ex.Message}");
                    }
                }
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[TOOL-TRACE] read failed: {ex.GetType().Name}: {ex.Message}");
        }
        collected.Reverse();
        return collected;
    }

    private string FileForDate(DateTime utcNow) =>
        Path.Combine(DirectoryPath, $"tool-trace-{utcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.jsonl");
}