
namespace Core.Memdir;

/// <summary>
/// 内存存储 - 持久化记忆管理
/// </summary>
public sealed partial class MemoryStore : ServiceEntity, IDisposable {
    private ImmutableHamT<string, MemoryEntry> _memories = ImmutableHamT<string, MemoryEntry>.Empty;
    private readonly string _storagePath;
    private readonly ILogger<MemoryStore>? _logger;
    private readonly IClockService _clock;
    private readonly IFileOperationService _fileOperationService;
    private readonly Lazy<Task> _loadTask;
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;

    /// <summary>
    /// 创建内存存储实例
    /// </summary>
    /// <param name="options">Memdir 配置选项,提供存储路径</param>
    /// <param name="fileOperationService">文件操作服务,用于持久化记忆</param>
    /// <param name="logger">可选的日志记录器</param>
    /// <param name="clock">可选的时钟服务,默认使用系统时钟</param>
    public MemoryStore(IOptions<MemdirOptions> options, IFileOperationService fileOperationService, ILogger<MemoryStore>? logger = null, IClockService? clock = null) {
        _storagePath = ResolveStoreFilePath(options?.Value?.StoragePath ?? throw new ArgumentNullException(nameof(options)));
        _fileOperationService = fileOperationService ?? throw new ArgumentNullException(nameof(fileOperationService));
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
        _memories = ImmutableHamT<string, MemoryEntry>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);
        _loadTask = new Lazy<Task>(
            () => LoadMemoriesAsync(CancellationToken.None),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// 异步初始化 — 首次访问时加载磁盘快照，重复调用复用同一加载任务；等待本身可被调用方取消。
    /// </summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        return _loadTask.Value.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// 添加记忆
    /// </summary>
    public MemoryEntry AddMemory(string content, MemoryType type = MemoryType.User, string? title = null, List<string>? tags = null, string? source = null) {
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("记忆内容不能为空或空白", nameof(content));
        var entry = MemoryEntry.Create(
            type: type,
            content: content,
            title: title,
            tags: tags,
            source: source,
            now: _clock.GetUtcNow());

        ImmutableInterlocked.Update(ref _memories, d => d.SetItem(entry.Id, entry));
        _logger?.LogInformation(L.T(StringKey.VaultLogStoreAddMemory), entry.Id, type);

        _ = SaveMemoriesAsync(_disposeCts.Token).WaitAsync(FeatureFlagCatalog.GetTimeSpan("MemoryStore.WaitTimeoutMs"), _disposeCts.Token).ConfigureAwait(false);
        return entry;
    }

    /// <summary>
    /// 搜索记忆
    /// </summary>
    public IEnumerable<MemoryEntry> Search(string query, MemoryType? type = null, int limit = 10) {
        ArgumentNullException.ThrowIfNull(query);
        if (limit < 0)
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "limit 不能为负数");
        var snapshot = Volatile.Read(ref _memories);
        var results = snapshot.Values;

        // 按类型过滤
        if (type.HasValue) {
            results = results.Where(m => m.Type == type.Value);
        }

        // 计算相关性分数
        var scoredResults = results.Select(m => new {
            Memory = m,
            Score = CalculateRelevanceScore(m, query)
        })
        .Where(x => x.Score > 0)
        .OrderByDescending(x => x.Score)
        .Take(limit)
        .ToList();

        // 更新访问统计
        foreach (var result in scoredResults) {
            var updated = result.Memory.WithAccessed(_clock.GetUtcNow());
            ImmutableInterlocked.Update(ref _memories, d => d.SetItem(updated.Id, updated));
        }

        return scoredResults.Select(x => x.Memory);
    }

    /// <summary>
    /// 按标签搜索 - 使用 HashSet 优化 O(n²) 查找
    /// </summary>
    public IEnumerable<MemoryEntry> SearchByTags(List<string> tags, int limit = 10) {
        ArgumentNullException.ThrowIfNull(tags);
        if (limit < 0)
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "limit 不能为负数");
        // 使用 HashSet 缓存标签，实现 O(1) 查找
        var tagSet = new HashSet<string>(tags, StringComparer.OrdinalIgnoreCase);

        return Volatile.Read(ref _memories).Values
            .Where(m => m.Tags.Any(t => tagSet.Contains(t)))
            .OrderByDescending(m => m.AccessCount)
            .ThenByDescending(m => m.CreatedAt)
            .Take(limit);
    }

    /// <summary>
    /// 按类型搜索
    /// </summary>
    public IEnumerable<MemoryEntry> SearchByType(MemoryType type, int limit = 10) {
        if (limit < 0)
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "limit 不能为负数");
        return Volatile.Read(ref _memories).Values
            .Where(m => m.Type == type)
            .OrderByDescending(m => m.AccessCount)
            .ThenByDescending(m => m.CreatedAt)
            .Take(limit);
    }

    /// <summary>
    /// 尝试获取记忆 — 命中时更新访问计数
    /// </summary>
    /// <param name="id">记忆标识</param>
    /// <param name="memory">命中的记忆条目</param>
    /// <returns>找到返回 true</returns>
    public bool TryGetMemory(string id, [NotNullWhen(true)] out MemoryEntry? memory) {
        ArgumentNullException.ThrowIfNull(id);
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("记忆 ID 不能为空或空白", nameof(id));
        if (Volatile.Read(ref _memories).TryGetValue(id, out var found)) {
            var updated = found.WithAccessed(_clock.GetUtcNow());
            ImmutableInterlocked.Update(ref _memories, d => d.SetItem(updated.Id, updated));
            memory = updated;
            return true;
        }

        memory = null;
        return false;
    }

    /// <summary>
    /// 删除记忆
    /// </summary>
    public bool DeleteMemory(string id) {
        ArgumentNullException.ThrowIfNull(id);
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("记忆 ID 不能为空或空白", nameof(id));
        var hadKey = Volatile.Read(ref _memories).ContainsKey(id);
        ImmutableInterlocked.Update(ref _memories, d => d.Remove(id));
        if (!hadKey) return false;

        _logger?.LogInformation(L.T(StringKey.VaultLogStoreDeleteMemory), id);
        _ = SaveMemoriesAsync(_disposeCts.Token).WaitAsync(FeatureFlagCatalog.GetTimeSpan("MemoryStore.WaitTimeout1Ms"), _disposeCts.Token).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// 归档记忆
    /// </summary>
    public bool ArchiveMemory(string id) {
        if (!Volatile.Read(ref _memories).TryGetValue(id, out var memory)) {
            return false;
        }

        var archived = memory.WithArchived(_clock.GetUtcNow());
        ImmutableInterlocked.Update(ref _memories, d => d.SetItem(id, archived));

        _logger?.LogInformation(L.T(StringKey.VaultLogStoreArchiveMemory), id);
        _ = SaveMemoriesAsync(_disposeCts.Token).WaitAsync(FeatureFlagCatalog.GetTimeSpan("MemoryStore.WaitTimeout2Ms"), _disposeCts.Token).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// 恢复记忆
    /// </summary>
    public bool RestoreMemory(string id) {
        if (!Volatile.Read(ref _memories).TryGetValue(id, out var memory)) {
            return false;
        }

        var restored = memory.WithUnarchived();
        ImmutableInterlocked.Update(ref _memories, d => d.SetItem(id, restored));

        _logger?.LogInformation(L.T(StringKey.VaultLogStoreRestoreMemory), id);
        _ = SaveMemoriesAsync(_disposeCts.Token).WaitAsync(FeatureFlagCatalog.GetTimeSpan("MemoryStore.WaitTimeout3Ms"), _disposeCts.Token).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// 获取所有记忆类型
    /// </summary>
    public IEnumerable<MemoryType> GetTypes() {
        return Volatile.Read(ref _memories).Values.Select(m => m.Type).Distinct().OrderBy(t => t);
    }

    /// <summary>
    /// 获取所有标签
    /// </summary>
    public IEnumerable<string> GetAllTags() {
        return Volatile.Read(ref _memories).Values.SelectMany(m => m.Tags).Distinct().OrderBy(t => t);
    }

    /// <summary>
    /// 获取统计信息
    /// </summary>
    public MemoryStatistics GetStatistics() {
        var snapshot = Volatile.Read(ref _memories);
        var memories = snapshot.Values;

        return new MemoryStatistics {
            TotalCount = snapshot.Count,
            TypeCounts = memories.GroupBy(m => m.Type)
                .ToDictionary(g => g.Key, g => g.Count()),
            TagCounts = memories.SelectMany(m => m.Tags)
                .GroupBy(t => t)
                .ToDictionary(g => g.Key, g => g.Count()),
            MostAccessed = memories.OrderByDescending(m => m.AccessCount).Take(5).ToList(),
            RecentlyAdded = memories.OrderByDescending(m => m.CreatedAt).Take(5).ToList(),
            ArchivedCount = memories.Count(m => m.IsArchived),
            ExpiredCount = memories.Count(m => m.IsExpired())
        };
    }

    /// <summary>
    /// 清理过期记忆
    /// </summary>
    public int CleanupExpired() {
        var expiredIds = Volatile.Read(ref _memories).Values
            .Where(m => !m.IsArchived && m.IsExpired())
            .Select(m => m.Id)
            .ToArray();

        foreach (var id in expiredIds) {
            ImmutableInterlocked.Update(ref _memories, d => d.Remove(id));
        }

        if (expiredIds.Length > 0) {
            _logger?.LogInformation(L.T(StringKey.VaultLogStoreCleanedExpired), expiredIds.Length);
            _ = SaveMemoriesAsync(_disposeCts.Token).WaitAsync(FeatureFlagCatalog.GetTimeSpan("MemoryStore.WaitTimeout4Ms"), _disposeCts.Token).ConfigureAwait(false);
        }

        return expiredIds.Length;
    }

    /// <summary>
    /// 自动提取记忆（简化实现）
    /// </summary>
    public void AutoExtractMemory(string content, string source) {
        // 提取关键信息（简化实现）
        var patterns = new Dictionary<string, MemoryType> {
            [@"重要[:：]\s*(.+?)(?=\n|$)"] = MemoryType.User,
            [@"记住[:：]\s*(.+?)(?=\n|$)"] = MemoryType.User,
            [@"TODO[:：]\s*(.+?)(?=\n|$)"] = MemoryType.Project,
            [@"FIXME[:：]\s*(.+?)(?=\n|$)"] = MemoryType.Project,
            [@"决策[:：]\s*(.+?)(?=\n|$)"] = MemoryType.Feedback
        };

        foreach (var pattern in patterns) {
            var matches = Regex.Matches(content, pattern.Key, RegexOptions.IgnoreCase);
            foreach (Match match in matches) {
                if (match.Groups.Count > 1) {
                    var memoryContent = match.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(memoryContent) && memoryContent.Length > 10) {
                        AddMemory(memoryContent, pattern.Value, null, new List<string> { "auto" }, source);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 计算相关性分数
    /// </summary>
    private double CalculateRelevanceScore(MemoryEntry memory, string query) {
        var score = 0.0;
        var queryWords = QueryWordHelper.ExtractQueryWords(query);

        var contentSpan = memory.Content.AsSpan();
        for (var i = 0; i < queryWords.Length; i++) {
            if (QueryWordHelper.ContainsOrdinalIgnoreCase(contentSpan, queryWords[i].AsSpan())) {
                score += 1.0;
            }
        }

        if (!string.IsNullOrEmpty(memory.Title)) {
            var titleSpan = memory.Title.AsSpan();
            for (var i = 0; i < queryWords.Length; i++) {
                if (QueryWordHelper.ContainsOrdinalIgnoreCase(titleSpan, queryWords[i].AsSpan())) {
                    score += 2.0;
                }
            }
        }

        // 标签匹配
        foreach (var tag in memory.Tags) {
            if (queryWords.Any(w => tag.Contains(w, StringComparison.OrdinalIgnoreCase))) {
                score += 2.0;
            }
        }

        // 访问频率加权
        score *= (1 + Math.Log(1 + memory.AccessCount));

        // 时间衰减
        var daysSinceCreated = (_clock.GetUtcNow() - memory.CreatedAt).TotalDays;
        score *= Math.Exp(-daysSinceCreated / 30.0); // 30天衰减

        // 类型权重
        score *= memory.Type.GetBaseRelevanceWeight();

        return score;
    }

    /// <summary>
    /// 加载记忆
    /// </summary>
    private async Task LoadMemoriesAsync(CancellationToken cancellationToken = default) {
        try {
            var result = await _fileOperationService.ReadFileAsync(_storagePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.Success) {
                return;
            }

            var memories = RelaxedJsonSerializer.Deserialize(result.Content, MemdirJsonContext.Default.ListMemoryEntry);

            if (memories != null) {
                ImmutableInterlocked.Update(ref _memories, d => {
                    foreach (var memory in memories)
                        d = d.SetItem(memory.Id, memory);
                    return d;
                });

                _logger?.LogInformation(L.T(StringKey.VaultLogStoreLoadedMemories), memories.Count);
            }
        } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.VaultLogStoreLoadFailed));
        }
    }

    /// <summary>
    /// 解析聚合记忆快照的文件路径。
    /// <para>
    /// <see cref="MemdirOptions.StoragePath"/> 是 memdir 的存储根目录（团队记忆、用户记忆都在其下），
    /// 快照文件必须落在根目录内；早期测试/显式覆盖会直接传 `.json` 文件路径，继续按文件处理。
    /// </para>
    /// </summary>
    private static string ResolveStoreFilePath(string storagePath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(storagePath);
        return storagePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? storagePath
            : Path.Combine(storagePath, "memories.json");
    }

    /// <summary>
    /// 保存记忆
    /// </summary>
    private async Task SaveMemoriesAsync(CancellationToken cancellationToken) {
        try {
            var memories = Volatile.Read(ref _memories).Values.ToList();
            var json = RelaxedJsonSerializer.Serialize(memories, MemdirIndentedJsonContext.Default);

            var result = await _fileOperationService.WriteFileAsync(_storagePath, json, cancellationToken).ConfigureAwait(false);
            if (result.Success) {
                _logger?.LogDebug(L.T(StringKey.VaultLogStoreSavedMemories), memories.Count);
            } else {
                _logger?.LogError(L.T(StringKey.VaultLogStoreSaveFailedError), result.ErrorMessage);
            }
        } catch (OperationCanceledException) { } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.VaultLogStoreSaveFailed));
        }
    }

    /// <summary>
    /// 取消并释放取消令牌源。
    /// </summary>
    public override void Dispose() {
        if (_disposed) return;
        _disposed = true;

        _disposeCts.CancelAndDisposeSafe(_logger);
        base.Dispose();
    }
}

/// <summary>
/// 内存统计
/// </summary>
public sealed partial class MemoryStatistics {
    /// <summary>记忆总数</summary>
    public int TotalCount { get; init; }
    /// <summary>按记忆类型分组的计数</summary>
    public Dictionary<MemoryType, int> TypeCounts { get; init; } = new();
    /// <summary>按标签分组的计数</summary>
    public Dictionary<string, int> TagCounts { get; init; } = new();
    /// <summary>访问频率最高的记忆列表</summary>
    public IReadOnlyList<MemoryEntry> MostAccessed { get; init; } = Array.Empty<MemoryEntry>();
    /// <summary>最近添加的记忆列表</summary>
    public IReadOnlyList<MemoryEntry> RecentlyAdded { get; init; } = Array.Empty<MemoryEntry>();
    /// <summary>已归档记忆数</summary>
    public int ArchivedCount { get; init; }
    /// <summary>已过期记忆数</summary>
    public int ExpiredCount { get; init; }
}