namespace JoinCode.Gui.WebHost;

/// <summary>tool/result 载荷（工具执行结果）</summary>
internal sealed class DshToolResultData {
    /// <summary>轮次</summary>
    public int Turn { get; set; }
    /// <summary>步骤</summary>
    public int Step { get; set; }
    /// <summary>工具结果消息</summary>
    public DshWireMessage Message { get; set; } = new();
}
