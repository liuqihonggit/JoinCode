namespace JoinCode.Gui.WebHost;

/// <summary>session/updateQueue 参数（QueueDock 行操作）</summary>
internal sealed class DshUpdateQueueArgs {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>队列项 ID（入队时分配的 GUID）</summary>
    public string ItemId { get; set; } = "";
    /// <summary>操作（edit/remove/steer）</summary>
    public DshUpdateQueueAction? Action { get; set; }
}
