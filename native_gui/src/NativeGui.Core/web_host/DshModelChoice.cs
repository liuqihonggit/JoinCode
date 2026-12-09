namespace JoinCode.Gui.WebHost;

/// <summary>模型选择</summary>
internal sealed class DshModelChoice {
    /// <summary>供应商</summary>
    public string Provider { get; set; } = "";
    /// <summary>模型</summary>
    public string Model { get; set; } = "";
    /// <summary>推理强度（协议里可选 — 缺失时必须整键省略，不能输出 null）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningEffort { get; set; }
}
