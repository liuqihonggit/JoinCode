namespace JoinCode.Gui.WebHost;

/// <summary>附件元数据</summary>
internal sealed class DshAttachmentInfo {
    /// <summary>附件 ID</summary>
    public AttachmentId AttachmentId { get; set; } = AttachmentId.Empty;
    /// <summary>媒体类型</summary>
    public string MediaType { get; set; } = "";
    /// <summary>字节数</summary>
    public int Bytes { get; set; }
    /// <summary>宽</summary>
    public int Width { get; set; }
    /// <summary>高</summary>
    public int Height { get; set; }
    /// <summary>文件名</summary>
    public string? Name { get; set; }
}
