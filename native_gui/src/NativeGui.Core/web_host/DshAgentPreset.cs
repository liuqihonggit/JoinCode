namespace JoinCode.Gui.WebHost;

/// <summary>代理预设（字段与 DSH agentPresets/list 结果严格对齐）</summary>
internal sealed class DshAgentPreset {
    /// <summary>ID</summary>
    public string Id { get; set; } = "";
    /// <summary>是否默认</summary>
    public bool IsDefault { get; set; }
    /// <summary>显示名</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    /// <summary>说明</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }
    /// <summary>加载失败原因（正常预设省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Broken { get; set; }
}
