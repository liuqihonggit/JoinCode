namespace JoinCode.Gui.WebHost;

/// <summary>fileUploads/upload 响应（receiptId 进 prompt 的 file part）</summary>
internal sealed class DshFileUploadResult {
    /// <summary>回执 ID（同时是 attachmentId）</summary>
    public string ReceiptId { get; set; } = "";
    /// <summary>文件元数据</summary>
    public DshUploadedFileInfo File { get; set; } = new();
}
