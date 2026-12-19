namespace Core.Context.Compression;

/// <summary>单个候选策略在一层评分链上的轨迹。</summary>
/// <param name="Strategy">策略名。</param>
/// <param name="Layer">评分层名。</param>
/// <param name="ScoreAfter">执行该层后的累计分数。</param>
/// <param name="Failed">该层是否失败（异常被诊断记录而非静默吞掉）。</param>
/// <param name="Reason">失败原因。</param>
internal sealed record StrategyScoreTrace(string Strategy, string Layer, double ScoreAfter, bool Failed, string? Reason);

/// <summary>候选评分上下文。</summary>
internal sealed class StrategyScoringContext {
    /// <summary>待评内容。</summary>
    public required string Content { get; init; }
    /// <summary>待评策略。</summary>
    public required ICompressionStrategy Strategy { get; init; }
    /// <summary>压缩选项。</summary>
    public required CompressionOptions Options { get; init; }
    /// <summary>候选内容类型。</summary>
    public ContentType ContentType { get; init; }
}

/// <summary>压缩策略评分累加器。</summary>
internal sealed class StrategyScoreState {
    /// <summary>当前累计分数。</summary>
    public double Score { get; set; }
}

/// <summary>压缩策略具名评分层。</summary>
internal interface ICompressionScoreStage {
    /// <summary>评分层名称。</summary>
    string Name { get; }
    /// <summary>执行评分并向轨迹写入结果。</summary>
    void Apply(StrategyScoringContext context, StrategyScoreState state, ICollection<StrategyScoreTrace> trace);
}

/// <summary>按优先级权重加分。</summary>
internal sealed class PriorityScoreStage(double weight) : ICompressionScoreStage {
    /// <inheritdoc />
    public string Name => "priority";
    /// <inheritdoc />
    public void Apply(StrategyScoringContext context, StrategyScoreState state, ICollection<StrategyScoreTrace> trace) {
        state.Score += context.Strategy.Priority * weight;
        trace.Add(new StrategyScoreTrace(context.Strategy.Name, Name, state.Score, false, null));
    }
}

/// <summary>按压缩比权重加分；估算异常显式记录失败轨迹并保持原分。</summary>
internal sealed class RatioScoreStage(double weight) : ICompressionScoreStage {
    /// <inheritdoc />
    public string Name => "ratio";
    /// <inheritdoc />
    public void Apply(StrategyScoringContext context, StrategyScoreState state, ICollection<StrategyScoreTrace> trace) {
        try {
            var ratio = context.Strategy.EstimateCompressionRatio(context.Content, context.Options);
            state.Score += (1 - ratio) * weight;
            trace.Add(new StrategyScoreTrace(context.Strategy.Name, Name, state.Score, false, null));
        } catch (Exception ex) {
            trace.Add(new StrategyScoreTrace(context.Strategy.Name, Name, state.Score, true, $"{ex.GetType().Name}: {ex.Message}"));
        }
    }
}

/// <summary>压缩策略具名评分链构建。</summary>
internal static class CompressionScoringChain {
    /// <summary>按配置的评分层顺序建链。</summary>
    internal static IReadOnlyList<ICompressionScoreStage> Build(CompressionStrategyData data) {
        var stages = new List<ICompressionScoreStage>(data.ScoringChain.Count);
        foreach (var name in data.ScoringChain) {
            stages.Add(name switch {
                "priority" => new PriorityScoreStage(data.PriorityWeight),
                "ratio" => new RatioScoreStage(data.RatioWeight),
                _ => throw new InvalidOperationException($"[COMPRESSION-SCORING] 未知评分层 '{name}'"),
            });
        }
        return stages;
    }

    /// <summary>对候选策略执行评分链并返回轨迹。</summary>
    internal static IReadOnlyList<StrategyScoreTrace> Score(
        ICompressionStrategy strategy,
        string content,
        ContentType contentType,
        IReadOnlyList<ICompressionScoreStage> stages) {
        var context = new StrategyScoringContext {
            Content = content,
            Strategy = strategy,
            Options = new CompressionOptions(),
            ContentType = contentType,
        };
        var state = new StrategyScoreState();
        var trace = new List<StrategyScoreTrace>(stages.Count);
        foreach (var stage in stages) {
            stage.Apply(context, state, trace);
        }
        return trace;
    }
}