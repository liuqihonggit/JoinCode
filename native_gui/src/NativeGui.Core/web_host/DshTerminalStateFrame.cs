namespace JoinCode.Gui.WebHost;

/// <summary>terminal/follow 状态帧</summary>
internal sealed class DshTerminalStateFrame {
    /// <summary>固定 state</summary>
    public string Type { get; set; } = "state";
    /// <summary>终端元数据</summary>
    public DshTerminalInfo Info { get; set; } = new();
}
