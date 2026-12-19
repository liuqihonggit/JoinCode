
namespace Core.Context.Compression;

/// <summary>
/// 压缩策略工厂实现
/// </summary>
public partial class CompressionStrategyFactory : ServiceEntity, ICompressionStrategyFactory {
    private readonly Dictionary<string, ICompressionStrategy> _strategies;
    private readonly Dictionary<ContentType, List<ICompressionStrategy>> _strategiesByType;
    private readonly ITelemetryService? _telemetryService;
    private readonly ILogger<CompressionStrategyFactory>? _logger;
    private readonly CompressionStrategyData _data;
    private readonly IReadOnlyList<ICompressionScoreStage> _stages;

    /// <summary>
    /// 构造压缩策略工厂，并注册默认策略
    /// </summary>
    /// <param name="telemetryService">可选的遥测服务</param>
    /// <param name="logger">可选日志器</param>
    public CompressionStrategyFactory(ITelemetryService? telemetryService = null, ILogger<CompressionStrategyFactory>? logger = null)
        : this(telemetryService, logger, CompressionStrategyData.Default) { }

    internal CompressionStrategyFactory(ITelemetryService? telemetryService, ILogger<CompressionStrategyFactory>? logger, CompressionStrategyData data) {
        _telemetryService = telemetryService;
        _logger = logger;
        _data = data;
        _stages = CompressionScoringChain.Build(data);
        _strategies = new Dictionary<string, ICompressionStrategy>(StringComparer.OrdinalIgnoreCase);
        _strategiesByType = new Dictionary<ContentType, List<ICompressionStrategy>>();

        foreach (var type in Enum.GetValues<ContentType>()) {
            _strategiesByType[type] = new List<ICompressionStrategy>();
        }

        RegisterDefaultStrategies();
    }

    /// <summary>
    /// 获取适合指定内容的策略
    /// </summary>
    /// <param name="content">内容</param>
    /// <param name="contentType">内容类型</param>
    /// <param name="strategy">压缩策略，如果没有找到则为 null</param>
    /// <returns>true=找到适合策略；false=没有找到</returns>
    public bool TryGetStrategy(string content, ContentType contentType, [NotNullWhen(true)] out ICompressionStrategy? strategy) {
        return TryGetStrategy(content, contentType, out strategy, out _);
    }

    internal bool TryGetStrategy(
        string content,
        ContentType contentType,
        [NotNullWhen(true)] out ICompressionStrategy? strategy,
        out IReadOnlyList<StrategyScoreTrace> trace) {
        strategy = null;
        trace = Array.Empty<StrategyScoreTrace>();
        if (!_strategiesByType.TryGetValue(contentType, out var strategies)) return false;

        var compatibleStrategies = strategies
            .Where(s => s.CanHandle(content, contentType))
            .OrderByDescending(s => s.Priority)
            .ToList();

        if (compatibleStrategies.Count == 0) return false;

        if (compatibleStrategies.Count == 1) {
            RecordStrategySelectionMetrics(compatibleStrategies[0].Name, contentType.ToString());
            strategy = compatibleStrategies[0];
            return true;
        }

        trace = SelectBestStrategy(compatibleStrategies, content, contentType, out var selected);
        LogFailedStages(trace);
        RecordStrategySelectionMetrics(selected.Name, contentType.ToString());
        strategy = selected;
        return true;
    }

    private void LogFailedStages(IReadOnlyList<StrategyScoreTrace> trace) {
        foreach (var item in trace) {
            if (item.Failed) {
                _logger?.LogWarning("[COMPRESSION-STRATEGY] 策略 {Strategy} 评分层 {Layer} 失败，已记录并跳过该层加分: {Reason}", item.Strategy, item.Layer, item.Reason);
            }
        }
    }

    /// <summary>
    /// 获取指定类型的所有策略，按优先级降序排列
    /// </summary>
    /// <param name="contentType">内容类型</param>
    /// <returns>策略列表</returns>
    public IEnumerable<ICompressionStrategy> GetStrategiesForType(ContentType contentType) {
        return _strategiesByType.TryGetValue(contentType, out var strategies)
            ? strategies.OrderByDescending(s => s.Priority).ToList()
            : Enumerable.Empty<ICompressionStrategy>();
    }

    /// <summary>
    /// 检查指定类型是否存在已注册的策略
    /// </summary>
    /// <param name="contentType">内容类型</param>
    /// <returns>是否存在策略</returns>
    public bool HasStrategyFor(ContentType contentType) {
        return _strategiesByType.TryGetValue(contentType, out var strategies) &&
               strategies.Count > 0;
    }

    /// <summary>
    /// 注册压缩策略
    /// </summary>
    /// <param name="strategy">策略实例</param>
    public void RegisterStrategy(ICompressionStrategy strategy) {
        ArgumentNullException.ThrowIfNull(strategy);

        if (_strategies.ContainsKey(strategy.Name)) {
            throw new InvalidOperationException(
                $"Strategy with name '{strategy.Name}' is already registered.");
        }

        _strategies[strategy.Name] = strategy;

        foreach (var contentType in strategy.SupportedContentTypes) {
            if (_strategiesByType.TryGetValue(contentType, out var list)) {
                list.Add(strategy);
            }
        }
    }

    /// <summary>
    /// 按名称注销策略
    /// </summary>
    /// <param name="strategyName">策略名称</param>
    /// <returns>是否成功注销</returns>
    public bool UnregisterStrategy(string strategyName) {
        if (!_strategies.TryGetValue(strategyName, out var strategy)) {
            return false;
        }

        _strategies.Remove(strategyName);

        foreach (var contentType in strategy.SupportedContentTypes) {
            if (_strategiesByType.TryGetValue(contentType, out var list)) {
                list.Remove(strategy);
            }
        }

        return true;
    }

    /// <summary>
    /// 获取所有已注册的策略，按名称升序排列
    /// </summary>
    /// <returns>所有策略</returns>
    public IEnumerable<ICompressionStrategy> GetAllStrategies() {
        return _strategies.Values.OrderBy(s => s.Name);
    }

    private void RegisterDefaultStrategies() {
        foreach (var name in _data.StrategyOrder) {
            ICompressionStrategy strategy = name switch {
                "CodeContentCompressor" => new CodeContentCompressor(),
                "DialogueCompressor" => new DialogueCompressor(),
                "ReferenceIndexCompressor" => new ReferenceIndexCompressor(),
                _ => throw new InvalidOperationException($"[COMPRESSION-STRATEGY] 未知内置策略 '{name}'"),
            };
            RegisterStrategy(strategy);
        }
    }

    private void RecordStrategySelectionMetrics(string strategyName, string contentType)
        => _telemetryService?.RecordCount("compression.strategy.selection.count", new() { ["strategy"] = strategyName, ["content_type"] = contentType }, "count", "Compression strategy selection count");

    private IReadOnlyList<StrategyScoreTrace> SelectBestStrategy(
        List<ICompressionStrategy> strategies,
        string content,
        ContentType contentType,
        out ICompressionStrategy bestStrategy) {
        var trace = new List<StrategyScoreTrace>();
        bestStrategy = strategies[0];
        var bestScore = double.MinValue;

        foreach (var strategy in strategies) {
            var candidateTrace = CompressionScoringChain.Score(strategy, content, contentType, _stages);
            trace.AddRange(candidateTrace);
            var score = candidateTrace.Count > 0 ? candidateTrace[candidateTrace.Count - 1].ScoreAfter : 0;
            if (score > bestScore) {
                bestScore = score;
                bestStrategy = strategy;
            }
        }

        return trace;
    }
}

/// <summary>
/// 压缩策略工厂扩展方法
/// </summary>
public static class CompressionStrategyFactoryExtensions {
    /// <summary>
    /// 批量注册策略
    /// </summary>
    public static void RegisterStrategies(
        this ICompressionStrategyFactory factory,
        IEnumerable<ICompressionStrategy> strategies) {
        foreach (var strategy in strategies) {
            factory.RegisterStrategy(strategy);
        }
    }

    /// <summary>
    /// 获取指定类型的最佳策略
    /// </summary>
    public static ICompressionStrategy? GetBestStrategyForType(
        this ICompressionStrategyFactory factory,
        ContentType contentType) {
        return factory.GetStrategiesForType(contentType).FirstOrDefault();
    }

    /// <summary>
    /// 检查是否存在指定名称的策略
    /// </summary>
    public static bool HasStrategy(
        this ICompressionStrategyFactory factory,
        string strategyName) {
        return factory.GetAllStrategies().Any(s =>
            s.Name.Equals(strategyName, StringComparison.OrdinalIgnoreCase));
    }
}