namespace Tools.Shell;

/// <summary>
/// 命令历史耗时记忆 — 落盘到用户本地状态目录，跨会话、跨上下文压缩存活（ADR 0172 时长记忆）
/// <para>
/// 只记"前台真正跑完"的命令：后台化、被中断的样本不代表命令本身的时长，记了反而误导推荐。
/// 同一条命令保留最近 <see cref="MaxSamples"/> 次，推荐值取 P75 × 1.25，且不低于工具默认值。
/// </para>
/// </summary>
public sealed class ToolDurationHistory : JoinCode.Abstractions.Interfaces.IToolDurationHistory {
    /// <summary>每条命令保留的样本数 — 足够平滑抖动，又不会让很久以前的历史永远压着</summary>
    internal static readonly int MaxSamples = FeatureFlagCatalog.GetInt("ToolDurationHistory.MaxSamples"); // yaml默认 8

    /// <summary>推荐超时安全上界 — 必须低于 SessionToolMap 硬上限（默认 30 分钟），免得推荐值自己撞到兜底处决</summary>
    internal static readonly int MaxSuggestMs = FeatureFlagCatalog.GetInt("ToolDurationHistory.MaxSuggestMs"); // yaml默认 25 * 60 * 1000

    /// <summary>样本下限（毫秒）— 低于此值多半是缓存命中或命令不存在，不进推荐</summary>
    private static readonly int MinSampleMs = FeatureFlagCatalog.GetInt("ToolDurationHistory.MinSampleMs"); // yaml默认 500

    /// <summary>样本上限（毫秒）— 超过 4 小时视为异常样本（进程被外部挂住），不进推荐</summary>
    private static readonly int MaxSampleMs = FeatureFlagCatalog.GetInt("ToolDurationHistory.MaxSampleMs"); // yaml默认 4 * 60 * 60 * 1000

    private readonly IFileSystem _fs;
    private readonly ILogger<ToolDurationHistory>? _logger;
    private readonly string _path;
    // 不可变快照 + CAS：读侧零锁、写侧无共享可变状态（对齐项目并发模型）
    private ImmutableDictionary<string, ImmutableArray<int>> _snapshot =
        ImmutableDictionary<string, ImmutableArray<int>>.Empty;
    private int _loadGate;

    /// <summary>构造 — 使用默认落盘位置</summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">日志（可选）</param>
    public ToolDurationHistory(IFileSystem fs, ILogger<ToolDurationHistory>? logger = null)
        : this(fs, DefaultPath(), logger) { }

    /// <summary>构造 — 指定落盘文件（测试用）</summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="path">JSON 文件绝对路径</param>
    /// <param name="logger">日志（可选）</param>
    internal ToolDurationHistory(IFileSystem fs, string path, ILogger<ToolDurationHistory>? logger = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _logger = logger;
    }

    /// <inheritdoc />
    public int SuggestTimeoutMs(string signature, int fallbackMs) {
        if (string.IsNullOrWhiteSpace(signature))
            return fallbackMs;

        EnsureLoaded();
        var typical = Percentile(signature, 0.75);
        if (typical is null)
            return fallbackMs;

        var suggested = (int)(typical.Value * 1.25);
        return Math.Min(MaxSuggestMs, Math.Max(fallbackMs, suggested));
    }

    /// <inheritdoc />
    public int? TypicalMs(string signature) {
        if (string.IsNullOrWhiteSpace(signature))
            return null;
        EnsureLoaded();
        return Percentile(signature, 0.5);
    }

    /// <inheritdoc />
    public void Record(string signature, int elapsedMs) {
        if (string.IsNullOrWhiteSpace(signature) || elapsedMs < MinSampleMs || elapsedMs > MaxSampleMs)
            return;

        EnsureLoaded();

        while (true) {
            var old = Volatile.Read(ref _snapshot);
            var current = old.TryGetValue(signature, out var samples) ? samples : ImmutableArray<int>.Empty;
            var next = current.Add(elapsedMs);
            if (next.Length > MaxSamples)
                next = next.RemoveRange(0, next.Length - MaxSamples);
            var updated = old.SetItem(signature, next);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _snapshot, updated, old), old)) {
                Persist();
                return;
            }
        }
    }

    /// <summary>
    /// 命令特征 — "工作目录末段 + 前两个非选项 token"，让"这个仓库的 dotnet build"是一条独立的记忆
    /// </summary>
    /// <param name="command">原始命令</param>
    /// <param name="workingDirectory">工作目录</param>
    /// <returns>特征键；无法解析时返回空串</returns>
    public static string Signature(string command, string? workingDirectory) {
        var trimmed = command?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return string.Empty;

        var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var head = new List<string>(2);
        foreach (var token in tokens) {
            if (head.Count >= 2)
                break;
            // 跳过紧随可执行名之后的选项（-c / --configuration），只留"工具 + 子命令"
            if (head.Count > 0 && (token.StartsWith('-') || token.StartsWith('/')))
                break;
            head.Add(token);
        }

        var dir = (workingDirectory ?? string.Empty).TrimEnd('\\', '/');
        var dirName = dir.Length == 0 ? string.Empty : Path.GetFileName(dir);
        var key = string.Join(' ', head).ToLowerInvariant();
        return dirName.Length == 0 ? key : $"{dirName.ToLowerInvariant()}::{key}";
    }

    private int? Percentile(string signature, double p) {
        var snapshot = Volatile.Read(ref _snapshot);
        if (!snapshot.TryGetValue(signature, out var samples) || samples.Length == 0)
            return null;
        var ordered = samples.Sort();
        var index = (int)Math.Ceiling(p * ordered.Length) - 1;
        return ordered[Math.Clamp(index, 0, ordered.Length - 1)];
    }

    private void EnsureLoaded() {
        if (Interlocked.CompareExchange(ref _loadGate, 1, 0) != 0)
            return;
        try {
            if (!_fs.FileExists(_path))
                return;
            // style-allow: sync-block — 记录/查询是同步 API，启动期一次性读历史小文件，改异步会污染整条调用链
            var json = _fs.ReadAllText(_path).AsTask().GetAwaiter().GetResult();
            var data = JsonSerializer.Deserialize(json, ToolDurationJsonContext.Default.DictionaryStringInt32Array);
            if (data is null)
                return;
            var builder = ImmutableDictionary.CreateBuilder<string, ImmutableArray<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in data) {
                if (pair.Value.Length == 0)
                    continue;
                builder[pair.Key] = [.. pair.Value.TakeLast(MaxSamples)];
            }
            _snapshot = builder.ToImmutable();
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // 历史损坏不该阻塞命令执行：丢弃这次读取，下次记录时整体重写
            _logger?.LogWarning(ex, "[ToolDurationHistory] 历史耗时读取失败，忽略: {Path}", _path);
            _snapshot = ImmutableDictionary<string, ImmutableArray<int>>.Empty;
        }
    }

    private void Persist() {
        try {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir) && !_fs.DirectoryExists(dir))
                _fs.CreateDirectory(dir);

            var snapshot = Volatile.Read(ref _snapshot);
            var payload = snapshot.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
            var json = JsonSerializer.Serialize(payload, ToolDurationJsonContext.Default.DictionaryStringInt32Array);

            // 临时文件 + 原子移动：崩溃时不会留下半截 JSON
            var temp = _path + ".tmp";
            // style-allow: sync-block — 落盘走同步 API，失败只丢历史耗时，不能影响命令返回
            _fs.WriteAllText(temp, json).AsTask().GetAwaiter().GetResult();
            _fs.MoveFile(temp, _path, overwrite: true);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // 落盘是增强能力：失败只损失"记住耗时"，绝不能影响命令本身
            _logger?.LogWarning(ex, "[ToolDurationHistory] 历史耗时落盘失败: {Path}", _path);
        }
    }

    private static string DefaultPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "JoinCode",
            "tool-durations.json");
}

/// <summary>
/// 时长历史 JSON 源生成上下文 — NativeAOT 下禁止反射序列化
/// </summary>
[JsonSerializable(typeof(Dictionary<string, int[]>))]
internal sealed partial class ToolDurationJsonContext : JsonSerializerContext;
