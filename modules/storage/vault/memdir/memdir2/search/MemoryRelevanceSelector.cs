namespace Core.Memdir;

/// <summary>
/// AI 相关性选择器接口
/// 基于查询语义选择最相关的记忆
/// </summary>
public interface IMemoryRelevanceSelector {
    /// <summary>
    /// 选择最相关的记忆
    /// </summary>
    /// <param name="memories">所有记忆</param>
    /// <param name="query">查询内容</param>
    /// <param name="maxResults">最大结果数；传 0 或负数时使用配置默认值</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>相关记忆列表</returns>
    Task<IReadOnlyList<ScoredMemory>> SelectRelevantMemoriesAsync(
        IEnumerable<MemoryEntry> memories,
        string query,
        int maxResults = 0,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 带分数的记忆
/// </summary>
public sealed record ScoredMemory(MemoryEntry Memory, double RelevanceScore) {
    /// <summary>各评分层的分数轨迹（诊断用，按配置链顺序）。</summary>
    internal IReadOnlyList<MemoryScoreTraceEntry> Trace { get; init; } = [];
}

/// <summary>
/// AI 相关性选择器实现
/// 使用具名评分层链计算关键词/标签/标题/类型/老化/访问频率贡献
/// </summary>
public sealed partial class MemoryRelevanceSelector : ServiceEntity, IMemoryRelevanceSelector {
    private readonly IMemoryAgeCalculator _ageCalculator;
    private readonly ILogger<MemoryRelevanceSelector>? _logger;
    private readonly IClockService _clock;
    private readonly MemoryRelevanceData _data;
    private readonly IReadOnlyList<IMemoryScoringLayer> _layers;

    /// <summary>
    /// 构造记忆相关性选择器
    /// </summary>
    /// <param name="ageCalculator">记忆老化计算器</param>
    /// <param name="logger">可选的日志记录器</param>
    /// <param name="clock">可选的时钟服务,为 null 则使用系统时钟</param>
    public MemoryRelevanceSelector(
        IMemoryAgeCalculator ageCalculator,
        ILogger<MemoryRelevanceSelector>? logger = null,
        IClockService? clock = null)
        : this(ageCalculator, logger, clock, MemoryRelevanceData.Default) { }

    internal MemoryRelevanceSelector(
        IMemoryAgeCalculator ageCalculator,
        ILogger<MemoryRelevanceSelector>? logger,
        IClockService? clock,
        MemoryRelevanceData data) {
        _ageCalculator = ageCalculator ?? throw new ArgumentNullException(nameof(ageCalculator));
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _layers = MemoryRelevanceScoringChain.Build(_data.ScoringChain);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ScoredMemory>> SelectRelevantMemoriesAsync(
        IEnumerable<MemoryEntry> memories,
        string query,
        int maxResults = 0,
        CancellationToken cancellationToken = default) {
        var now = _clock.GetUtcNow();
        var queryWords = QueryWordHelper.ExtractWords(query, minLength: _data.MinWordLength);
        var queryWordAc = AhoCorasick.CreateBool(queryWords, ignoreCase: true);
        var limit = maxResults <= 0 ? _data.DefaultMaxResults : maxResults;

        var memoryList = memories.ToList();
        var scoredMemories = memoryList
            .Where(m => !m.IsArchived && !m.IsExpired(now))
            .Select(m => ScoreMemory(m, queryWords, queryWordAc, now))
            .Where(sm => sm.RelevanceScore > 0)
            .OrderByDescending(sm => sm.RelevanceScore)
            .Take(limit)
            .ToImmutableList();

        _logger?.LogDebug(
            "Selected {Count} relevant memories from {Total} for query: {Query}",
            scoredMemories.Count,
            memoryList.Count,
            query[..Math.Min(50, query.Length)]);

        return Task.FromResult<IReadOnlyList<ScoredMemory>>(scoredMemories);
    }

    /// <summary>
    /// 为单个记忆打分 — 按配置的具名评分层链执行并输出轨迹
    /// </summary>
    internal ScoredMemory ScoreMemory(MemoryEntry memory, HashSet<string> queryWords, AhoCorasick<bool> queryWordAc, DateTime now) {
        var context = new MemoryScoringContext(memory, queryWords, queryWordAc, now, _ageCalculator, _data.Weights);
        var state = new MemoryScoreState();
        foreach (var layer in _layers) {
            layer.Apply(context, state);
        }
        return new ScoredMemory(memory, Math.Min(state.Score, _data.MaxScore)) { Trace = state.Trace };
    }
}