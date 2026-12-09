namespace JoinCode.Gui.WebHost;

/// <summary>消息来源（用户输入或模型产出）</summary>
internal sealed class DshWireMessageSource {
    /// <summary>来源类型（user / model）</summary>
    public string Kind { get; set; } = "user";
    /// <summary>触发该消息的请求标识（用户来源）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RpcId { get; set; }
    /// <summary>供应商（模型来源）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Provider { get; set; }
    /// <summary>模型标识（模型来源）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Model { get; set; }
    /// <summary>工具调用标识（工具结果来源）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CallId { get; set; }
}
