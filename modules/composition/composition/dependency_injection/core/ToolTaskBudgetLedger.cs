namespace Core.DependencyInjection;

/// <summary>预算账本一条记录 — 一次后台任务实际运行时长与其当时生效预算（TASK367）。</summary>
public sealed record ToolTaskBudgetRecord {
    /// <summary>来源类别（<see cref="ToolTaskBudgetLedger.CategoryShell"/> 等）。</summary>
    public required string Category { get; init; }

    /// <summary>任务句柄（taskId / buildId / pid:startTicks / agentId）。</summary>
    public required string Handle { get; init; }

    /// <summary>人读主题（命令 / 工具名 / 子代理描述；可空串）。</summary>
    public string Subject { get; init; } = string.Empty;

    /// <summary>本次实际运行时长（毫秒）。</summary>
    public long ActualMs { get; init; }

    /// <summary>本次运行期间生效的预算（毫秒）— 超预算记录即"上次预算超时"的校准依据。</summary>
    public long BudgetMs { get; init; }

    /// <summary>本次实际时长是否超出当时生效预算。</summary>
    public bool Overrun { get; init; }

    /// <summary>完成时刻（Unix 毫秒，UTC）。</summary>
    public long FinishedAtMs { get; init; }
}

/// <summary>预算账本 NativeAOT JSON 上下文（TASK367）。</summary>
[JsonSerializable(typeof(ToolTaskBudgetRecord))]
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
public sealed partial class ToolTaskBudgetLedgerJsonContext : JsonSerializerContext;

/// <summary>
/// 后台任务预算账本（TASK367）— 每次后台任务结束把实际耗时记入 JSONL；
/// 最近一次「超预算」记录在有效期内用于校准下一次同类预算（按上次超时抬高，避免同类任务次次贴线）。
/// <para>文件 <c>{JccDirectory}/budget/tool-task-ledger.jsonl</c>，只追加单行 JSON；写失败只打诊断日志，不阻断回合（ADR 0198 失败降级）。</para>
/// <para>同句柄只记一次（幂等）：摘要收集会被每轮、闸门校验多次调用，重复收录不得重复追加。</para>
/// </summary>
public sealed class ToolTaskBudgetLedger {
    /// <summary>shell 后台任务类别。</summary>
    public const string CategoryShell = "shell";

    /// <summary>前台进程表类别。</summary>
    public const string CategoryProcess = "process";

    /// <summary>编译队列类别。</summary>
    public const string CategoryBuild = "build";

    /// <summary>托管工具任务类别。</summary>
    public const string CategoryToolTask = "tooltask";

    /// <summary>后台子代理类别。</summary>
    public const string CategoryAgent = "agent";

    /// <summary>单次加载最多保留的历史记录条数 — 超出只读末尾并回写裁剪，避免文件无限膨胀。</summary>
    public const int MaxRecords = 500;

    private readonly IFileSystem? _fs;
    private readonly string? _filePath;
    private readonly TimeSpan _overrunMemory;
    private readonly ConcurrentDictionary<string, ToolTaskBudgetRecord> _records = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ToolTaskBudgetRecord> _latestOverruns = new(StringComparer.Ordinal);

    /// <summary>生产默认账本 — 落在用户 Jcc 数据目录，内存窗口取参数目录。</summary>
    public ToolTaskBudgetLedger()
        : this(FileSystemFactory.Create(), DefaultFilePath(), ToolTaskBudgetConfig.OverrunMemory) {
    }

    /// <summary>创建账本并从已有文件恢复最近记录。</summary>
    /// <param name="fs">文件系统抽象；null 表示纯内存（单测用）。</param>
    /// <param name="filePath">账本文件路径；null 表示纯内存。</param>
    /// <param name="overrunMemory">上次超时校准预算的有效期。</param>
    public ToolTaskBudgetLedger(IFileSystem? fs, string? filePath, TimeSpan overrunMemory) {
        _fs = fs;
        _filePath = filePath;
        _overrunMemory = overrunMemory;
        Load();
    }

    /// <summary>默认账本路径（<c>{JccDirectory}/budget/tool-task-ledger.jsonl</c>）。</summary>
    /// <returns>绝对路径。</returns>
    public static string DefaultFilePath() =>
        Path.Combine(AppDataPaths.Default.JccDirectory, "budget", "tool-task-ledger.jsonl");

    /// <summary>纯内存账本（单测 / 无持久化宿主）。</summary>
    /// <param name="overrunMemory">上次超时校准预算的有效期。</param>
    /// <returns>账本实例。</returns>
    public static ToolTaskBudgetLedger InMemory(TimeSpan overrunMemory) => new(null, null, overrunMemory);

    /// <summary>
    /// 记录一次任务实际运行时长；同 (类别, 句柄) 只记一次。
    /// </summary>
    /// <param name="record">预算记录。</param>
    /// <returns>true=新记录已记入；false=重复句柄或参数无效被忽略。</returns>
    public bool Record(ToolTaskBudgetRecord record) {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.Category) || string.IsNullOrWhiteSpace(record.Handle) || record.ActualMs <= 0)
            return false;

        if (!_records.TryAdd(KeyOf(record.Category, record.Handle), record))
            return false;

        Remember(record, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Append(record);
        return true;
    }

    /// <summary>读取某类别的最近一次超预算记录（仅在有效期内）。</summary>
    /// <param name="category">来源类别。</param>
    /// <param name="record">命中的超预算记录。</param>
    /// <returns>true=有效期内的上次超预算存在。</returns>
    public bool TryGetLastOverrun(string category, [NotNullWhen(true)] out ToolTaskBudgetRecord? record) {
        if (_latestOverruns.TryGetValue(category, out var candidate)) {
            var ageMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - candidate.FinishedAtMs;
            if (ageMs >= 0 && ageMs <= (long)_overrunMemory.TotalMilliseconds) {
                record = candidate;
                return true;
            }
        }
        record = null;
        return false;
    }

    /// <summary>按 (类别, 句柄) 查已记录条目（单测 / 验收查询用）。</summary>
    /// <param name="category">来源类别。</param>
    /// <param name="handle">任务句柄。</param>
    /// <param name="record">命中的记录。</param>
    /// <returns>是否已记录。</returns>
    public bool TryGetRecord(string category, string handle, [NotNullWhen(true)] out ToolTaskBudgetRecord? record) =>
        _records.TryGetValue(KeyOf(category, handle), out record);

    private static string KeyOf(string category, string handle) => $"{category}:{handle}";

    private void Remember(ToolTaskBudgetRecord record, long nowMs) {
        if (!record.Overrun)
            return;
        if (nowMs - record.FinishedAtMs > (long)_overrunMemory.TotalMilliseconds)
            return;
        _latestOverruns.AddOrUpdate(
            record.Category,
            record,
            (_, existing) => record.FinishedAtMs >= existing.FinishedAtMs ? record : existing);
    }

    private void Load() {
        if (_fs is null || string.IsNullOrEmpty(_filePath) || !_fs.FileExists(_filePath))
            return;

        try {
            var lines = _fs.ReadAllLines(_filePath);
            if (lines.Length == 0)
                return;

            var start = Math.Max(0, lines.Length - MaxRecords);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            for (var i = start; i < lines.Length; i++)
                LoadLine(lines[i], nowMs);

            if (start > 0)
                TrimToTail(lines, start);
        } catch (Exception ex) {
            Diag.WriteLine($"[BUDGET-LEDGER] 读取失败（按空账本继续，不阻断回合）：{ex.GetType().Name}: {ex.Message}");
        }
    }

    private void LoadLine(string line, long nowMs) {
        var trimmed = line.Trim();
        if (trimmed.Length == 0)
            return;

        try {
            var record = RelaxedJsonSerializer.Deserialize(trimmed, ToolTaskBudgetLedgerJsonContext.Default.ToolTaskBudgetRecord);
            if (record is null || string.IsNullOrWhiteSpace(record.Category) || string.IsNullOrWhiteSpace(record.Handle) || record.ActualMs <= 0)
                return;
            _records.TryAdd(KeyOf(record.Category, record.Handle), record);
            Remember(record, nowMs);
        } catch (JsonException ex) {
            Diag.WriteLine($"[BUDGET-LEDGER] 跳过坏行：{ex.Message}");
        }
    }

    private void TrimToTail(string[] lines, int start) {
        if (_fs is null || string.IsNullOrEmpty(_filePath))
            return;

        var kept = string.Join(Environment.NewLine, lines.Skip(start)) + Environment.NewLine;
        _fs.WriteAllText(_filePath, kept).AsTask().GetAwaiter().GetResult(); // style-allow: sync-block — 预算账本启动裁剪契约: 构造期同步完成，失败不阻断回合
    }

    private void Append(ToolTaskBudgetRecord record) {
        if (_fs is null || string.IsNullOrEmpty(_filePath))
            return;

        try {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory) && !_fs.DirectoryExists(directory))
                _fs.CreateDirectory(directory);
            var json = RelaxedJsonSerializer.Serialize(record, ToolTaskBudgetLedgerJsonContext.Default);
            _fs.AppendAllText(_filePath, json + Environment.NewLine).AsTask().GetAwaiter().GetResult(); // style-allow: sync-block — 预算账本同步追加契约: 与感知台账一致，失败只打诊断不阻断回合
        } catch (Exception ex) {
            Diag.WriteLine($"[BUDGET-LEDGER] 追加失败（不阻断回合）：{ex.GetType().Name}: {ex.Message}");
        }
    }
}