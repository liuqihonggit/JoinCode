namespace JoinCode.Gui.WebHost;

/// <summary>WebSocket 流打开请求（/api/remote.mux）</summary>
internal sealed class DshStreamOpen {
    /// <summary>固定为 open</summary>
    public string Type { get; set; } = "";
    /// <summary>流 ID（服务端在 item 中回填）</summary>
    public string StreamId { get; set; } = "";
    /// <summary>端点名，如 $events / workspace/follow / session/follow</summary>
    public string Endpoint { get; set; } = "";
    /// <summary>载荷</summary>
    public DshRpcRequestPayload? Payload { get; set; }
}
