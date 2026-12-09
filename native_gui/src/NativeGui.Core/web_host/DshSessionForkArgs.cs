namespace JoinCode.Gui.WebHost;

/// <summary>session/fork 参数</summary>
internal sealed class DshSessionForkArgs {
    /// <summary>源会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>分叉点事件序号（可选；v1 全量复制，深化项）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? AtSeq { get; set; }
}
