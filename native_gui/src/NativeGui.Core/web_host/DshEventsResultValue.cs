namespace JoinCode.Gui.WebHost;

/// <summary>$events/result 回帖响应（前端只看 ok，无业务载荷）</summary>
internal sealed class DshEventsResultValue;
/// <summary>
/// $events 流上的取消帧（宿主→前端）：告知该 waterfall 已结算/取消，前端停止等待并关闭卡片。
/// 对齐 DSH gateway finishRemoteEvent 在每次结算后下发 <c>{type:"cancel", eventId}</c>。
/// </summary>
internal sealed class DshWaterfallCancelFrame {
    /// <summary>固定为 cancel</summary>
    public string Type { get; set; } = "cancel";
    /// <summary>已结算的 waterfall 关联 ID</summary>
    public string EventId { get; set; } = "";
}
