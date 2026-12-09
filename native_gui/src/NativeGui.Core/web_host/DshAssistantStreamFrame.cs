namespace JoinCode.Gui.WebHost;

/// <summary>逐字流的一帧：start → chunk* → end（瞬态，不落日志、不占序号）</summary>
internal sealed class DshAssistantStreamFrame {
    /// <summary>帧类型（start / chunk / end）</summary>
    public string Type { get; set; } = "start";
    /// <summary>尝试身份</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AttemptId { get; set; }
    /// <summary>流版本（每帧 +1，前端强校验）</summary>
    public int Revision { get; set; }
    /// <summary>尝试开始时的持久游标（仅 start）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? StartedAfterSeq { get; set; }
    /// <summary>轮次号（仅 start）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Turn { get; set; }
    /// <summary>步骤号（仅 start）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Step { get; set; }
    /// <summary>chunk 序号（仅 chunk，从 0 起）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Index { get; set; }
    /// <summary>产出时间（仅 chunk，毫秒时间戳）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Time { get; set; }
    /// <summary>delta 载荷（仅 chunk）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Chunk { get; set; }
    /// <summary>结算（仅 end）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshAssistantStreamOutcome? Outcome { get; set; }
}
