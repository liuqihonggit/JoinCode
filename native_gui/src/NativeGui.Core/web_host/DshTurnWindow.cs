namespace JoinCode.Gui.WebHost;

/// <summary>按轮次补齐历史的窗口参数</summary>
internal sealed class DshTurnWindow {
    /// <summary>最少消息条数</summary>
    public int MinMessages { get; set; }
    /// <summary>最少轮次数</summary>
    public int MinTurns { get; set; }
}
