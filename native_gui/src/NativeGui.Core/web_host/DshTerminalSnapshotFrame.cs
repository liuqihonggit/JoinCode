namespace JoinCode.Gui.WebHost;

/// <summary>terminal/follow 首帧：屏幕恢复基线</summary>
internal sealed class DshTerminalSnapshotFrame {
    /// <summary>固定 snapshot</summary>
    public string Type { get; set; } = "snapshot";
    /// <summary>已产生的输出序号</summary>
    public long Sequence { get; set; }
    /// <summary>回放基线（原始输出尾部，xterm 重放即可恢复屏幕）</summary>
    public string Screen { get; set; } = "";
    /// <summary>终端元数据</summary>
    public DshTerminalInfo Info { get; set; } = new();
}
