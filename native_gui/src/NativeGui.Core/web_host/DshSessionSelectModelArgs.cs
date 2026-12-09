namespace JoinCode.Gui.WebHost;

/// <summary>session/selectModel 参数</summary>
internal sealed class DshSessionSelectModelArgs {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>供应商</summary>
    public string Provider { get; set; } = "";
    /// <summary>模型 ID</summary>
    public string Model { get; set; } = "";
    /// <summary>推理强度（low/medium/high/max，可选）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningEffort { get; set; }
}
