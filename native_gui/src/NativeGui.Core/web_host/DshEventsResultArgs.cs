namespace JoinCode.Gui.WebHost;

/// <summary>$events/result 回帖参数（前端→宿主，POST /api/$events/result）</summary>
internal sealed class DshEventsResultArgs {
    /// <summary>$events 就绪帧下发的 clientId</summary>
    public ClientId ClientId { get; set; } = ClientId.Empty;
    /// <summary>waterfall 帧的 eventId</summary>
    public string EventId { get; set; } = "";
    /// <summary>监听器处理结果</summary>
    public DshEventOutcome? Outcome { get; set; }
}
