namespace JoinCode.Gui.WebHost;

/// <summary>会话投影块（<c>kind=sequenced</c> 表示投影值挂在真实事件序号上）</summary>
internal sealed class DshSessionProjections {
    /// <summary>投影种类（sequenced / cached）</summary>
    public string Kind { get; set; } = "sequenced";
    /// <summary>投影对应的会话事件序号</summary>
    public long AsOfSeq { get; set; }
    /// <summary>投影键值</summary>
    public DshSessionProjectionValues Values { get; set; } = new();
}
