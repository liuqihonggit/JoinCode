namespace JoinCode.Gui.WebHost;

/// <summary>上传文件元数据</summary>
internal sealed class DshUploadedFileInfo {
    /// <summary>附件 ID</summary>
    public string AttachmentId { get; set; } = "";
    /// <summary>文件名</summary>
    public string Name { get; set; } = "";
    /// <summary>字节数</summary>
    public int Bytes { get; set; }
}
