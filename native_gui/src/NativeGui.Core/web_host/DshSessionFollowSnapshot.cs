namespace JoinCode.Gui.WebHost;

/// <summary>session/follow 打开快照（前端据 <c>cursor=-1</c> + 空 <c>records</c> 判定空日志）</summary>
internal sealed class DshSessionFollowSnapshot {
    /// <summary>空日志页尾光标（与前端 emptyCursor 对齐；页尾光标必须等于请求光标）</summary>
    internal const long EmptyCursor = -1;
    /// <summary>固定为 snapshot</summary>
    public string Type { get; set; } = "snapshot";
    /// <summary>会话头</summary>
    public DshSessionHeader Header { get; set; } = new();
    /// <summary>页尾光标（空日志固定 -1，与前端 emptyCursor 对齐）</summary>
    public long Cursor { get; set; } = EmptyCursor;
    /// <summary>历史事件页（由引擎转录投影：turn/step 脚手架 + 消息）</summary>
    public List<DshSessionRecord> Records { get; set; } = [];
    /// <summary>是否还有更早的历史页（空日志为 false，前端据此不再请求 session/page）</summary>
    public bool HasMore { get; set; }
    /// <summary>会话投影（协议必需；前端用来渲染标题与模型选择）</summary>
    public DshSessionProjectionSnapshot Projections { get; set; } = new();
    /// <summary>助手流基线（前端传 assistantStream:true 时必需，revision=0 表示无进行中的尝试）</summary>
    public DshAssistantStreamBaseline AssistantStream { get; set; } = new();
}
