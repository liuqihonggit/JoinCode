namespace JoinCode.Gui.WebHost;

/// <summary>session/attachment 参数</summary>
internal sealed class DshSessionAttachmentArgs {
    /// <summary>会话/代理（上传时的 owner）</summary>
    public string SessionId { get; set; } = "";
    /// <summary>附件 ID</summary>
    public AttachmentId AttachmentId { get; set; } = AttachmentId.Empty;
}
