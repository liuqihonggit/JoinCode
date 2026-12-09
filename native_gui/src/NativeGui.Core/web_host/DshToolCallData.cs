namespace JoinCode.Gui.WebHost;

/// <summary>tool/call 载荷（模型请求调用工具）</summary>
internal sealed class DshToolCallData {
    /// <summary>轮次</summary>
    public int Turn { get; set; }
    /// <summary>步骤</summary>
    public int Step { get; set; }
    /// <summary>工具调用标识</summary>
    public string CallId { get; set; } = "";
    /// <summary>工具名</summary>
    public string Name { get; set; } = "";
    /// <summary>调用参数（原始 JSON 文本）</summary>
    public string Arguments { get; set; } = "";
}
