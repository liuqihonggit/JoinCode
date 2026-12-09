namespace Core.Bridge;

/// <summary>服务器状态数据</summary>
public sealed record ServerStatusData {
    /// <summary>工具数量</summary>
    [JsonPropertyName("toolCount")]
    public required int ToolCount { get; init; }

    /// <summary>技能数量</summary>
    [JsonPropertyName("skillCount")]
    public required int SkillCount { get; init; }

    /// <summary>Unix 毫秒时间戳</summary>
    [JsonPropertyName("timestamp")]
    public required long Timestamp { get; init; }
}
