namespace JoinCode.Gui.WebHost;

/// <summary>terminal/follow 输出帧</summary>
internal sealed class DshTerminalOutputFrame {
    /// <summary>固定 output</summary>
    public string Type { get; set; } = "output";
    /// <summary>输出序号（单调递增）</summary>
    public long Sequence { get; set; }
    /// <summary>原始输出（UTF-8 文本，含 ANSI）</summary>
    public string Data { get; set; } = "";
}
