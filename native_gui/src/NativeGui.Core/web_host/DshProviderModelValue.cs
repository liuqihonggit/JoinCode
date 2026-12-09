namespace JoinCode.Gui.WebHost;

/// <summary>模型行（前端 DeepSeekModelsEditor 的字段集）</summary>
internal sealed class DshProviderModelValue {
    /// <summary>模型 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>显示名（空表示跟随 ID）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    /// <summary>上下文窗口</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ContextWindow { get; set; }
    /// <summary>最大输出 token（引擎配置无此字段，写入时显式拒绝而非静默丢弃）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxTokens { get; set; }
    /// <summary>输入模态（text / image；空表示未指定，写入时沿用原模型能力）</summary>
    public List<string> InputModalities { get; set; } = [];
}
