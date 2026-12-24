namespace JoinCode.Gui.WebHost;

/// <summary>附件落盘记录（{receiptId}.json）</summary>
internal sealed class DshAttachmentRecord {
    /// <summary>附件 ID</summary>
    public AttachmentId AttachmentId { get; set; } = AttachmentId.Empty;
    /// <summary>文件名</summary>
    public string Name { get; set; } = "";
    /// <summary>媒体类型（四类图片）</summary>
    public string MediaType { get; set; } = "";
    /// <summary>字节数</summary>
    public int Bytes { get; set; }
    /// <summary>宽</summary>
    public int Width { get; set; }
    /// <summary>高</summary>
    public int Height { get; set; }
}
