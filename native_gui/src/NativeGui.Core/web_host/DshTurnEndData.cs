namespace JoinCode.Gui.WebHost;

/// <summary>turn/end 载荷</summary>
internal sealed class DshTurnEndData {
    /// <summary>轮次</summary>
    public int Turn { get; set; }
    /// <summary>结束原因</summary>
    public DshTurnEndReason Reason { get; set; } = new();
}
