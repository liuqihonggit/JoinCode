namespace JoinCode.Gui.WebHost;

/// <summary>逐字流信封（推给 <c>session/follow</c> 流的瞬态项，<c>type</c> 用于前端分流）</summary>
internal sealed class DshAssistantStreamEnvelope {
    /// <summary>固定为 assistant-stream</summary>
    public string Type { get; set; } = "assistant-stream";
    /// <summary>帧内容</summary>
    public DshAssistantStreamFrame Frame { get; set; } = new();
}
