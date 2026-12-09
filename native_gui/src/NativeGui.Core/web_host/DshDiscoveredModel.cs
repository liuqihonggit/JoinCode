namespace JoinCode.Gui.WebHost;

/// <summary>发现到的模型（字段与 DSH 契约同形）</summary>
internal sealed class DshDiscoveredModel {
    /// <summary>模型 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>显示名（无独立名称时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    /// <summary>上下文窗口（供应商未提供时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ContextWindow { get; set; }
    /// <summary>最大输出 token（供应商未提供时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxTokens { get; set; }
    /// <summary>输入模态（供应商未提供时为空数组）</summary>
    public List<string> InputModalities { get; set; } = [];
}
