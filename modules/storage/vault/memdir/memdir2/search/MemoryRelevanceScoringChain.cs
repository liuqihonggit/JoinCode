namespace Core.Memdir;

/// <summary>单层评分轨迹：层 id 与应用后的当前分数。</summary>
internal sealed record MemoryScoreTraceEntry(string Layer, double ScoreAfter);

/// <summary>评分层共享上下文（只读输入）。</summary>
internal sealed record MemoryScoringContext(
    MemoryEntry Memory,
    HashSet<string> QueryWords,
    AhoCorasick<bool> QueryWordAc,
    DateTime Now,
    IMemoryAgeCalculator AgeCalculator,
    MemoryRelevanceWeights Weights);

/// <summary>评分层可变状态。</summary>
internal sealed class MemoryScoreState {
    /// <summary>当前累计分数。</summary>
    public double Score { get; set; }

    /// <summary>按层顺序追加的轨迹。</summary>
    public List<MemoryScoreTraceEntry> Trace { get; } = [];
}

/// <summary>具名记忆评分层。</summary>
internal interface IMemoryScoringLayer {
    /// <summary>层稳定 id（与 YAML scoring_chain 一致）。</summary>
    string Id { get; }

    /// <summary>对当前状态应用本层规则。</summary>
    void Apply(MemoryScoringContext context, MemoryScoreState state);
}

/// <summary>
/// 记忆相关性评分层链 — 按 <c>memory_relevance.yml</c> 顺序执行，
/// 各层把层 id 与分数写入轨迹，数值语义与旧实现默认值对齐。
/// </summary>
internal static class MemoryRelevanceScoringChain {
    /// <summary>按配置顺序实例化评分层。</summary>
    internal static IReadOnlyList<IMemoryScoringLayer> Build(IReadOnlyList<string> order) {
        ArgumentNullException.ThrowIfNull(order);
        return order.Select(id => Create(id)).ToArray();
    }

    private static IMemoryScoringLayer Create(string id) => id switch {
        "keyword" => new KeywordLayer(),
        "tags" => new TagLayer(),
        "title" => new TitleLayer(),
        "type-weight" => new TypeWeightLayer(),
        "aging-blend" => new AgingBlendLayer(),
        "access-frequency" => new AccessFrequencyLayer(),
        _ => throw new InvalidOperationException($"[MEMORY-SCORING-CHAIN] 未知评分层 '{id}'"),
    };

    /// <summary>关键词匹配：匹配词数 / 查询词数 * keyword 权重。</summary>
    private sealed class KeywordLayer : IMemoryScoringLayer {
        /// <inheritdoc />
        public string Id => "keyword";

        /// <inheritdoc />
        public void Apply(MemoryScoringContext context, MemoryScoreState state) {
            var memoryWords = QueryWordHelper.ExtractWords(context.Memory.Content);
            var matchingWords = context.QueryWords.Count(word =>
                memoryWords.Contains(word) ||
                (QueryWordHelper.ContainsCjk(word) && QueryWordHelper.ContainsOrdinalIgnoreCase(context.Memory.Content.AsSpan(), word.AsSpan())));
            if (matchingWords > 0 && context.QueryWords.Count > 0) {
                state.Score += (double)matchingWords / context.QueryWords.Count * context.Weights.Keyword;
            }
            state.Trace.Add(new MemoryScoreTraceEntry(Id, state.Score));
        }
    }

    /// <summary>标签匹配：每个命中标签累加 tag 权重。</summary>
    private sealed class TagLayer : IMemoryScoringLayer {
        /// <inheritdoc />
        public string Id => "tags";

        /// <inheritdoc />
        public void Apply(MemoryScoringContext context, MemoryScoreState state) {
            var tagMatches = context.Memory.Tags.Count(tag => context.QueryWordAc.ContainsAny(tag.AsSpan()));
            state.Score += tagMatches * context.Weights.Tag;
            state.Trace.Add(new MemoryScoreTraceEntry(Id, state.Score));
        }
    }

    /// <summary>标题匹配：标题命中比例 * title 权重；无查询词时避免 0/0。</summary>
    private sealed class TitleLayer : IMemoryScoringLayer {
        /// <inheritdoc />
        public string Id => "title";

        /// <inheritdoc />
        public void Apply(MemoryScoringContext context, MemoryScoreState state) {
            if (!string.IsNullOrEmpty(context.Memory.Title) && context.QueryWords.Count > 0) {
                var titleWords = QueryWordHelper.ExtractWords(context.Memory.Title);
                var titleMatches = context.QueryWords.Count(word =>
                    titleWords.Contains(word) ||
                    (QueryWordHelper.ContainsCjk(word) && QueryWordHelper.ContainsOrdinalIgnoreCase(context.Memory.Title.AsSpan(), word.AsSpan())));
                state.Score += (double)titleMatches / context.QueryWords.Count * context.Weights.Title;
            }
            state.Trace.Add(new MemoryScoreTraceEntry(Id, state.Score));
        }
    }

    /// <summary>类型权重：MemoryType 基础权重乘以可配置缩放系数。</summary>
    private sealed class TypeWeightLayer : IMemoryScoringLayer {
        /// <inheritdoc />
        public string Id => "type-weight";

        /// <inheritdoc />
        public void Apply(MemoryScoringContext context, MemoryScoreState state) {
            state.Score *= context.Memory.Type.GetBaseRelevanceWeight() * context.Weights.TypeWeight;
            state.Trace.Add(new MemoryScoreTraceEntry(Id, state.Score));
        }
    }

    /// <summary>老化混合：仅已有正分时混合当前分与老化分；全未命中保持 0。</summary>
    private sealed class AgingBlendLayer : IMemoryScoringLayer {
        /// <inheritdoc />
        public string Id => "aging-blend";

        /// <inheritdoc />
        public void Apply(MemoryScoringContext context, MemoryScoreState state) {
            if (state.Score > 0) {
                var agedScore = context.AgeCalculator.CalculateAgedRelevance(context.Memory, context.Now);
                state.Score = state.Score * context.Weights.AgingCurrent + agedScore * context.Weights.AgingCalculated;
            }
            state.Trace.Add(new MemoryScoreTraceEntry(Id, state.Score));
        }
    }

    /// <summary>访问频率加权与分数上限裁剪。</summary>
    private sealed class AccessFrequencyLayer : IMemoryScoringLayer {
        /// <inheritdoc />
        public string Id => "access-frequency";

        /// <inheritdoc />
        public void Apply(MemoryScoringContext context, MemoryScoreState state) {
            var accessCount = Math.Max(0, context.Memory.AccessCount);
            state.Score *= 1 + Math.Log(1 + accessCount, context.Weights.LogBase) * context.Weights.AccessFrequency;
            state.Score = Math.Min(state.Score, context.Weights.MaxScore);
            state.Trace.Add(new MemoryScoreTraceEntry(Id, state.Score));
        }
    }
}