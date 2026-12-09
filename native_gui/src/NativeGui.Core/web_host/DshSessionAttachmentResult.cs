namespace JoinCode.Gui.WebHost;

/// <summary>session/attachment 响应（前端聊天内图片渲染）</summary>
internal sealed class DshSessionAttachmentResult {
    /// <summary>附件元数据</summary>
    public DshAttachmentInfo Attachment { get; set; } = new();
    /// <summary>base64 数据</summary>
    public string Data { get; set; } = "";
}
