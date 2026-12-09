namespace JoinCode.Gui.WebHost;

/// <summary>上传请求体</summary>
internal sealed class DshFileUploadRequest {
    /// <summary>base64 数据</summary>
    public string Data { get; set; } = "";
    /// <summary>文件名（可选）</summary>
    public string? Name { get; set; }
}
