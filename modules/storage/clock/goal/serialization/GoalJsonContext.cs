namespace Core.Goal;

/// <summary>
/// 目标相关 JSON 序列化上下文 — NativeAOT 兼容
/// </summary>
[JsonSerializable(typeof(GoalEvaluationJson))]
[JsonSerializable(typeof(JoinCode.Abstractions.Models.Goal.GoalState))]
[JsonSerializable(typeof(JoinCode.Abstractions.Models.Goal.GoalEvaluationResult))]
[JsonSerializable(typeof(GoalSwarmPlanJson))]
[JsonSerializable(typeof(ApiMessageDocument))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, PropertyNameCaseInsensitive = true)]
public partial class GoalJsonContext : JsonSerializerContext;

/// <summary>
/// 评估器返回的 JSON 格式
/// </summary>
public sealed class GoalEvaluationJson {
    /// <summary>目标是否已完成</summary>
    [JsonPropertyName("completed")]
    public bool Completed { get; set; }

    /// <summary>评估原因</summary>
    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;
}