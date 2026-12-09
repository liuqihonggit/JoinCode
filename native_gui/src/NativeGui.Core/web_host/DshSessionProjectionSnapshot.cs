namespace JoinCode.Gui.WebHost;

/// <summary>单个会话的投影快照（session/projections 返回；会话不存在时为 null）</summary>
internal sealed class DshSessionProjectionSnapshot {
    /// <summary>投影对应的会话事件序号</summary>
    public long AsOfSeq { get; set; }
    /// <summary>投影键值</summary>
    public DshSessionProjectionValues Values { get; set; } = new();
}
