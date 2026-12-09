namespace Core.Configuration;

/// <summary>
/// 工具评分配置 — 对齐 CS 版 ToolScoreSettings
/// </summary>
public sealed class ToolScoreSettingsJson {
    /// <summary>工具成功时的评分增量</summary>
    [JsonPropertyName("successDelta")]
    public int? SuccessDelta { get; init; }

    /// <summary>工具失败时的评分扣减量</summary>
    [JsonPropertyName("failDelta")]
    public int? FailDelta { get; init; }

    /// <summary>工具告警阈值分数</summary>
    [JsonPropertyName("warningThreshold")]
    public int? WarningThreshold { get; init; }

    /// <summary>评分下限</summary>
    [JsonPropertyName("scoreMin")]
    public int? ScoreMin { get; init; }

    /// <summary>评分上限</summary>
    [JsonPropertyName("scoreMax")]
    public int? ScoreMax { get; init; }

    /// <summary>每小时评分衰减率</summary>
    [JsonPropertyName("decayRatePerHour")]
    public double? DecayRatePerHour { get; init; }

    /// <summary>衰减后恢复到的基准分数</summary>
    [JsonPropertyName("decayRecoveryScore")]
    public int? DecayRecoveryScore { get; init; }
}
