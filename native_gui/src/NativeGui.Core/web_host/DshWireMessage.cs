namespace JoinCode.Gui.WebHost;

/// <summary>会话消息（user/message、assistant/message 共用形状）</summary>
internal sealed class DshWireMessage {
    /// <summary>消息身份</summary>
    public string Id { get; set; } = "";
    /// <summary>角色（user / assistant）</summary>
    public string Role { get; set; } = "";
    /// <summary>内容块</summary>
    public List<DshWireContentBlock> Content { get; set; } = [];
    /// <summary>消息来源</summary>
    public DshWireMessageSource Source { get; set; } = new();
    /// <summary>工具结果对应的调用标识（仅 tool 角色）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolCallId? ToolCallId { get; set; }
    /// <summary>是否工具错误（仅 tool 角色）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsError { get; set; }
}
