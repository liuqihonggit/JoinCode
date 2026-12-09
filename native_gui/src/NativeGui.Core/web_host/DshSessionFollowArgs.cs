namespace JoinCode.Gui.WebHost;

/// <summary>session/follow 参数（流式端点：打开会话事件流）</summary>
internal sealed class DshSessionFollowArgs {
    /// <summary>订阅地址（普通会话或子代理）</summary>
    public DshSessionAddress? Address { get; set; }
    /// <summary>是否订阅助手流式增量基线（前端固定传 true）</summary>
    public bool? AssistantStream { get; set; }
    /// <summary>快照最多携带的历史条数（省略表示默认窗口）</summary>
    public int? MaxMessages { get; set; }
}
