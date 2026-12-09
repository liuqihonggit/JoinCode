namespace JoinCode.Gui.WebHost;

/// <summary>agentPresets/read 结果</summary>
internal sealed class DshAgentPresetReadResult {
    /// <summary>预设 ID</summary>
    public string AgentPreset { get; set; } = "";
    /// <summary>预设正文</summary>
    public string Content { get; set; } = "";
    /// <summary>显示名</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    /// <summary>说明</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }
}
