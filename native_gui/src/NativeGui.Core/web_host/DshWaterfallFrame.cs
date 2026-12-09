namespace JoinCode.Gui.WebHost;

/// <summary>
/// $events 流上的 waterfall 帧（宿主→前端）。前端 dsh-api-gateway parseRemoteEventFrame 硬校验：
/// 必须且只能含 type/event/eventId/agentId/request 五键；request 禁含 agent/signal（前端 dispatchWaterfall 自行注入）。
/// </summary>
internal sealed class DshWaterfallFrame {
    /// <summary>固定为 waterfall</summary>
    public string Type { get; set; } = "waterfall";
    /// <summary>事件名（如 approval/request）</summary>
    public string Event { get; set; } = "";
    /// <summary>本次请求的关联 ID（回帖 $events/result 用）</summary>
    public string EventId { get; set; } = "";
    /// <summary>目标 Agent/会话身份（前端按此路由到对应会话 scope 的监听器）</summary>
    public string AgentId { get; set; } = "";
    /// <summary>请求载荷（事件专属结构；approval 为 toolName/reason/callId?）</summary>
    public JsonElement Request { get; set; }
}
