namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 记忆时间账本 — ADR 0251 唯一写入时间真相。
/// <para>JSON 结构 <c>{schema_version, updated_at, entries[{path, recorded_at, kind}]}</c> 位于
/// <c>{cwd}/{AppDataFolder}/memory/timestamps.json</c>；首次登记为准，防止触碰洗白陈旧记忆。
/// 账本损坏或开关关闭时调用方回退文件 mtime，不阻断记忆读取。</para>
/// </summary>
public static partial class MemoryTimestampLedger {
    /// <summary>账本文件名。</summary>
    public const string FileName = "timestamps.json";

    /// <summary>账本结构版本。</summary>
    public const int SchemaVersion = 1;

    private static readonly System.Text.UTF8Encoding Utf8NoBom = new(false);

    /// <summary>单条记忆的时间记录。</summary>
    public sealed record Entry(string Path, DateTimeOffset RecordedAt, string Kind);

    /// <summary>账本快照。</summary>
    public sealed record Ledger(int SchemaVersion, DateTimeOffset UpdatedAt, IReadOnlyList<Entry> Entries);

    /// <summary>JSON 序列化 DTO。</summary>
    public sealed class LedgerDto {
        /// <summary>账本结构版本。</summary>
        public int SchemaVersion { get; set; } = 1;
        /// <summary>最近一次登记时间（UTC）。</summary>
        public DateTimeOffset UpdatedAt { get; set; }
        /// <summary>条目清单。</summary>
        public List<EntryDto> Entries { get; set; } = new();
    }

    /// <summary>JSON 条目 DTO。</summary>
    public sealed class EntryDto {
        /// <summary>记忆文件规范化路径键。</summary>
        public string Path { get; set; } = string.Empty;
        /// <summary>首次登记时间（UTC）。</summary>
        public DateTimeOffset RecordedAt { get; set; }
        /// <summary>记忆类别。</summary>
        public string Kind { get; set; } = "user";
    }

    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true)]
    [JsonSerializable(typeof(LedgerDto))]
    public partial class LedgerJsonContext : JsonSerializerContext;

    /// <summary>解析账本绝对路径：<c>{workingDirectory}/{AppDataFolder}/memory/timestamps.json</c>。</summary>
    public static string ResolvePath(string workingDirectory) {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        return System.IO.Path.Combine(MetaMemoryContract.ResolveMemoryDirectory(workingDirectory), FileName);
    }

    /// <summary>判定路径是否为账本文件本身（账本不是记忆正文）。</summary>
    public static bool IsLedgerFile(string? filePath, string workingDirectory) {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        try {
            return string.Equals(System.IO.Path.GetFullPath(filePath), ResolvePath(workingDirectory), StringComparison.OrdinalIgnoreCase);
        } catch {
            return false;
        }
    }

    /// <summary>把文件路径归一化为账本键：工作目录内用相对 <c>/</c> 路径，目录外用绝对路径。</summary>
    public static string ToKey(string workingDirectory, string filePath) {
        var full = System.IO.Path.GetFullPath(filePath);
        var root = System.IO.Path.GetFullPath(workingDirectory);
        var sep = System.IO.Path.DirectorySeparatorChar;
        if (full.Equals(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(root + sep, StringComparison.OrdinalIgnoreCase)) {
            return System.IO.Path.GetRelativePath(root, full).Replace('\\', '/');
        }
        return full.Replace('\\', '/');
    }

    /// <summary>从账本快照查找指定记忆文件的写入时间；无记录返回 <see langword="null"/>。</summary>
    public static DateTimeOffset? FindRecordedAt(Ledger ledger, string workingDirectory, string filePath) {
        if (ledger.Entries.Count == 0 || string.IsNullOrWhiteSpace(filePath)) return null;
        var key = ToKey(workingDirectory, filePath);
        return ledger.Entries
            .FirstOrDefault(e => string.Equals(e.Path, key, StringComparison.OrdinalIgnoreCase))?
            .RecordedAt;
    }

    /// <summary>读取账本；缺失或损坏返回空账本（fail-soft）。</summary>
    public static async Task<Ledger> ReadAsync(IFileSystem fs, string workingDirectory, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var path = ResolvePath(workingDirectory);
        if (!fs.FileExists(path)) return Empty();
        try {
            return Parse(await fs.ReadAllTextAsync(path, ct).ConfigureAwait(false));
        } catch (Exception ex) {
            Diag.WriteLine($"[MEM-FRESHNESS] 账本读取失败，回退 mtime: {ex.Message}");
            return Empty();
        }
    }

    private static Ledger Empty() => new(SchemaVersion, DateTimeOffset.MinValue, Array.Empty<Entry>());

    private static Ledger Parse(string json) {
        var dto = JsonSerializer.Deserialize(json, LedgerJsonContext.Default.LedgerDto);
        if (dto?.Entries is null) return Empty();
        var entries = dto.Entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Path) && e.RecordedAt != default)
            .Select(e => new Entry(e.Path, e.RecordedAt.ToUniversalTime(), string.IsNullOrWhiteSpace(e.Kind) ? "user" : e.Kind))
            .ToArray();
        return new Ledger(dto.SchemaVersion, dto.UpdatedAt == default ? DateTimeOffset.MinValue : dto.UpdatedAt.ToUniversalTime(), entries);
    }

    /// <summary>
    /// 幂等登记记忆写入时间；首次登记为准。仅登记命中 <see cref="MemoryFreshnessNote.IsMemoryFile"/> 的路径，
    /// 开关关闭或登记异常均返回 <see langword="false"/> 且不阻断写入。
    /// </summary>
    public static async Task<bool> TryRecordAsync(
        IFileSystem fs,
        string workingDirectory,
        string filePath,
        string kind = "user",
        DateTimeOffset? now = null,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        if (!JccFeatureFlags.MemoryFreshnessEnabled || !JccFeatureFlags.MemoryFreshnessJsonLedgerEnabled) return false;
        if (string.IsNullOrWhiteSpace(filePath) || IsLedgerFile(filePath, workingDirectory)) return false;
        if (!MemoryFreshnessNote.IsMemoryFile(filePath)) return false;
        try {
            var key = ToKey(workingDirectory, filePath);
            var ledger = await ReadAsync(fs, workingDirectory, ct).ConfigureAwait(false);
            if (ledger.Entries.Any(e => string.Equals(e.Path, key, StringComparison.OrdinalIgnoreCase))) return false;

            var recordedAt = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
            var entries = ledger.Entries
                .Append(new Entry(key, recordedAt, kind))
                .Select(e => new EntryDto { Path = e.Path, RecordedAt = e.RecordedAt, Kind = e.Kind })
                .ToList();
            var dto = new LedgerDto { SchemaVersion = SchemaVersion, UpdatedAt = recordedAt, Entries = entries };
            var path = ResolvePath(workingDirectory);
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory) && !fs.DirectoryExists(directory))
                fs.CreateDirectory(directory);
            await fs.WriteAllTextAsync(path, JsonSerializer.Serialize(dto, LedgerJsonContext.Default.LedgerDto), Utf8NoBom, ct).ConfigureAwait(false);
            return true;
        } catch (Exception ex) {
            Diag.WriteLine($"[MEM-FRESHNESS] 账本登记失败: {ex.Message}");
            return false;
        }
    }
}
