
namespace Core.Memdir;

/// <summary>
/// 记忆扫描器接口
/// 发现和索引记忆文件
/// </summary>
public interface IMemoryScanner {
    /// <summary>
    /// 扫描所有记忆
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>记忆条目列表</returns>
    Task<IReadOnlyList<MemoryEntry>> ScanAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 扫描特定类型的记忆
    /// </summary>
    /// <param name="type">记忆类型</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>记忆条目列表</returns>
    Task<IReadOnlyList<MemoryEntry>> ScanByTypeAsync(MemoryType type, CancellationToken cancellationToken = default);

    /// <summary>
    /// 扫描特定目录的记忆
    /// </summary>
    /// <param name="directory">目录路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>记忆条目列表</returns>
    Task<IReadOnlyList<MemoryEntry>> ScanDirectoryAsync(string directory, CancellationToken cancellationToken = default);
}

/// <summary>
/// 记忆扫描器实现
/// </summary>
public sealed partial class MemoryScanner : ServiceEntity, IMemoryScanner {
    private readonly IMemoryPaths _memoryPaths;
    private readonly ILogger<MemoryScanner>? _logger;
    private readonly IFileSystem _fs;

    /// <summary>
    /// 创建记忆扫描器实例
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="memoryPaths">记忆路径解析器</param>
    /// <param name="logger">可选的日志记录器</param>
    public MemoryScanner(IFileSystem fs, IMemoryPaths memoryPaths, ILogger<MemoryScanner>? logger = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _memoryPaths = memoryPaths ?? throw new ArgumentNullException(nameof(memoryPaths));
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemoryEntry>> ScanAllAsync(CancellationToken cancellationToken = default) {
        var allMemories = new ConcurrentBag<MemoryEntry>();

        // 扫描所有记忆类型
        var types = Enum.GetValues<MemoryType>();
        var tasks = types.Select(type => Task.Run(async () => {
            var memories = await ScanByTypeAsync(type, cancellationToken).ConfigureAwait(false);
            foreach (var memory in memories) {
                allMemories.Add(memory);
            }
        }, cancellationToken));

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var result = allMemories.ToImmutableList();
        _logger?.LogInformation("Scanned {Count} memories from all types", result.Count);

        return result;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MemoryEntry>> ScanByTypeAsync(MemoryType type, CancellationToken cancellationToken = default) {
        var directory = _memoryPaths.GetMemoryDirectoryByType(type);
        // 用户记忆目录下嵌着 feedback 子目录（由 MemoryType.Feedback 单独扫）。若 User 类型也递归，
        // ScanAllAsync 会把 feedback 下的记忆收两遍；用户记忆本体只落在目录顶层，所以只扫顶层。
        var option = type == MemoryType.User ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories;
        return ScanDirectoryAsync(directory, option, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MemoryEntry>> ScanDirectoryAsync(string directory, CancellationToken cancellationToken = default)
        => ScanDirectoryAsync(directory, SearchOption.AllDirectories, cancellationToken);

    /// <summary>
    /// 扫描特定目录的记忆（可指定是否递归子目录）
    /// </summary>
    /// <param name="directory">目录路径</param>
    /// <param name="searchOption">子目录搜索方式</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>记忆条目列表</returns>
    public async Task<IReadOnlyList<MemoryEntry>> ScanDirectoryAsync(string directory, SearchOption searchOption, CancellationToken cancellationToken = default) {
        if (!_fs.DirectoryExists(directory)) {
            _logger?.LogDebug("Memory directory does not exist: {Directory}", directory);
            return ImmutableList<MemoryEntry>.Empty;
        }

        var memories = new ConcurrentBag<MemoryEntry>();
        var files = _fs.GetFiles(directory, "*.json", searchOption);

        _logger?.LogDebug("Scanning {Count} memory files in {Directory}", files.Length, directory);

        var tasks = files.Select(file => Task.Run(async () => {
            try {
                var memory = await LoadMemoryAsync(file, cancellationToken).ConfigureAwait(false);
                if (memory != null) {
                    memories.Add(memory);
                }
            } catch (JsonException) {
                // 记忆目录树里还有别的写入方（AssistantDailyLog 的 daily-logs 是 {date,entries}），
                // schema 不是 MemoryEntry 的文件属于「不是记忆」而非损坏，降级为 Debug，不向用户刷异常栈。
                _logger?.LogDebug("Skipped non-memory JSON file: {File}", file);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "Failed to load memory from {File}", file);
            }
        }, cancellationToken));

        await Task.WhenAll(tasks).ConfigureAwait(false);

        return memories.ToImmutableList();
    }

    /// <summary>
    /// 从文件加载记忆
    /// </summary>
    private async Task<MemoryEntry?> LoadMemoryAsync(string filePath, CancellationToken cancellationToken) {
        var memory = await _fs.ReadAndDeserializeAsync(filePath, MemdirJsonContext.Default.MemoryEntry, cancellationToken).ConfigureAwait(false);

        if (memory == null) {
            return null;
        }

        // 验证文件路径与记忆 ID 匹配
        var expectedFileName = $"{memory.Id}.json";
        var actualFileName = Path.GetFileName(filePath);

        if (!string.Equals(expectedFileName, actualFileName, StringComparison.OrdinalIgnoreCase)) {
            _logger?.LogWarning(
                "Memory ID mismatch: expected {Expected}, found {Actual} in {File}",
                expectedFileName, actualFileName, filePath);
        }

        return memory;
    }

    /// <summary>
    /// 索引记忆(建立快速查找索引)
    /// </summary>
    /// <param name="memories">待索引的记忆条目集合</param>
    /// <returns>构建完成的记忆索引</returns>
    public MemoryIndex BuildIndex(IEnumerable<MemoryEntry> memories) {
        var index = new MemoryIndex();

        foreach (var memory in memories) {
            index.AddByType(memory.Type, memory);

            foreach (var tag in memory.Tags) {
                index.AddByTag(tag, memory);
            }

            if (!string.IsNullOrEmpty(memory.Source)) {
                index.AddBySource(memory.Source, memory);
            }
        }

        _logger?.LogInformation(
            "Built memory index: {TypeCount} types, {TagCount} tags, {SourceCount} sources",
            index.ByType.Count,
            index.ByTag.Count,
            index.BySource.Count);

        return index;
    }
}

/// <summary>
/// 记忆索引
/// </summary>
public sealed partial class MemoryIndex {
    private readonly ConcurrentDictionary<MemoryType, List<MemoryEntry>> _byType = new();
    /// <summary>
    /// 按类型索引
    /// </summary>
    public IReadOnlyDictionary<MemoryType, List<MemoryEntry>> ByType => _byType;

    private readonly ConcurrentDictionary<string, List<MemoryEntry>> _byTag = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// 按标签索引
    /// </summary>
    public IReadOnlyDictionary<string, List<MemoryEntry>> ByTag => _byTag;

    private readonly ConcurrentDictionary<string, List<MemoryEntry>> _bySource = new();
    /// <summary>
    /// 按来源索引
    /// </summary>
    public IReadOnlyDictionary<string, List<MemoryEntry>> BySource => _bySource;

    /// <summary>按类型添加索引条目。</summary>
    internal void AddByType(MemoryType type, MemoryEntry entry) =>
        _byType.AddOrUpdate(type, [entry], (_, list) => { list.Add(entry); return list; });

    /// <summary>按标签添加索引条目。</summary>
    internal void AddByTag(string tag, MemoryEntry entry) =>
        _byTag.AddOrUpdate(tag, [entry], (_, list) => { list.Add(entry); return list; });

    /// <summary>按来源添加索引条目。</summary>
    internal void AddBySource(string source, MemoryEntry entry) =>
        _bySource.AddOrUpdate(source, [entry], (_, list) => { list.Add(entry); return list; });

    /// <summary>
    /// 查找特定类型的记忆
    /// </summary>
    public IReadOnlyList<MemoryEntry> FindByType(MemoryType type) {
        return ByType.TryGetValue(type, out var list)
            ? list.AsReadOnly()
            : Array.Empty<MemoryEntry>();
    }

    /// <summary>
    /// 查找特定标签的记忆
    /// </summary>
    public IReadOnlyList<MemoryEntry> FindByTag(string tag) {
        return ByTag.TryGetValue(tag, out var list)
            ? list.AsReadOnly()
            : Array.Empty<MemoryEntry>();
    }

    /// <summary>
    /// 查找特定来源的记忆
    /// </summary>
    public IReadOnlyList<MemoryEntry> FindBySource(string source) {
        return BySource.TryGetValue(source, out var list)
            ? list.AsReadOnly()
            : Array.Empty<MemoryEntry>();
    }
}

/// <summary>
/// ConcurrentDictionary 扩展
/// </summary>
internal static class ConcurrentDictionaryExtensions {
    /// <summary>添加或更新字典中的值。</summary>
    /// <param name="dictionary">目标字典。</param>
    /// <param name="key">键。</param>
    /// <param name="addValue">键不存在时添加的值。</param>
    /// <param name="updateValueFactory">键存在时更新值的工厂函数。</param>
    /// <returns>添加或更新后的值。</returns>
    public static TValue AddOrUpdate<TKey, TValue>(
        this ConcurrentDictionary<TKey, TValue> dictionary,
        TKey key,
        TValue addValue,
        Func<TKey, TValue, TValue> updateValueFactory)
        where TKey : notnull {
        return dictionary.AddOrUpdate(key, addValue, updateValueFactory);
    }
}