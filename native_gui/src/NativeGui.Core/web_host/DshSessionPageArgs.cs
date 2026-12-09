namespace JoinCode.Gui.WebHost;

/// <summary>session/page 参数：取 throughSeq 之前（不含 beforeSeq 及之后）的较早历史</summary>
internal sealed class DshSessionPageArgs {
    /// <summary>订阅地址</summary>
    public DshSessionAddress? Address { get; set; }
    /// <summary>窗口上界（含）</summary>
    public long ThroughSeq { get; set; }
    /// <summary>分页游标（不含），省略表示从最新往下取</summary>
    public long? BeforeSeq { get; set; }
    /// <summary>最多返回的记录条数</summary>
    public int? MaxMessages { get; set; }
    /// <summary>按轮次补齐的窗口（暂忽略）</summary>
    public DshTurnWindow? TurnWindow { get; set; }
}
