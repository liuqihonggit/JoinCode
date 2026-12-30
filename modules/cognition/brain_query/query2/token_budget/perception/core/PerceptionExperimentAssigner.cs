namespace Core.Query.Perception;

/// <summary>
/// 感知实验分流与选项应用（DSG078）— 纯函数确定性哈希，单位 sessionId；
/// 同一会话跨查询/跨电脑命中同一变体，不依赖本机状态。
/// </summary>
internal static class PerceptionExperimentAssigner {
    private const string Salt = "jcc-perception-experiment-v1";

    /// <summary>按会话 ID 确定性分配变体；权重必须为正（目录加载时已校验）。</summary>
    public static PerceptionExperimentVariant Assign(PerceptionExperimentDescriptor experiment, SessionId sessionId) {
        var totalWeight = experiment.Variants.Sum(static variant => variant.Weight);
        var key = $"{experiment.Id}:{experiment.Version}:{sessionId}:{Salt}";
        var digest = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var hash = ((uint)digest[0] << 24) | ((uint)digest[1] << 16) | ((uint)digest[2] << 8) | digest[3];
        var bucket = (int)(hash % (uint)totalWeight);
        var cumulative = 0;
        foreach (var variant in experiment.Variants) {
            cumulative += variant.Weight;
            if (bucket < cumulative) return variant;
        }
        return experiment.Variants[^1];
    }

    /// <summary>把变体的选项顺序应用到推荐并打上实验分组标记。</summary>
    public static PerceptionRecommendation Apply(
        PerceptionRecommendation recommendation, PerceptionExperimentDescriptor experiment, PerceptionExperimentVariant variant) {
        var ordered = variant.OptionOrder.Count == 0
            ? recommendation.Options
            : OrderOptions(recommendation, experiment, variant);
        return recommendation with {
            Options = ordered,
            ExperimentId = ExperimentId.From(experiment.Id),
            ExperimentVariant = variant.Id,
        };
    }

    private static IReadOnlyList<PerceptionOption> OrderOptions(
        PerceptionRecommendation recommendation, PerceptionExperimentDescriptor experiment, PerceptionExperimentVariant variant) {
        var optionMap = recommendation.Options.ToDictionary(static option => option.OptionId);
        return variant.OptionOrder.Select(optionId =>
            optionMap.TryGetValue(OptionId.From(optionId), out var option)
                ? option
                : throw new InvalidOperationException(
                    $"[PERCEPTION-EXPERIMENT] 实验 {experiment.Id} 变体 {variant.Id} 引用了推荐中不存在的选项: {optionId}")).ToArray();
    }
}