namespace JoinCode.Gui.WebHost;

/// <summary>§events 就绪项</summary>
internal sealed class DshEventsReady {
    /// <summary>固定为 ready</summary>
    public string Type { get; set; } = "ready";
    /// <summary>客户端标识</summary>
    public ClientId ClientId { get; set; } = ClientId.Empty;
    /// <summary>宿主信息</summary>
    public DshHostInfo Host { get; set; } = new();
}
