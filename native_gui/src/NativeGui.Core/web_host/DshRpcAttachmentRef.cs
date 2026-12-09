namespace JoinCode.Gui.WebHost;

/// <summary>multipart 附件引用（part 为 Blob 字段名）</summary>
internal sealed class DshRpcAttachmentRef {
    /// <summary>value 内字段路径</summary>
    public string[] Path { get; set; } = [];
    /// <summary>编码方式，恒为 bytes</summary>
    public string Codec { get; set; } = "bytes";
    /// <summary>Blob 部件名（如 bytes-0）</summary>
    public string Part { get; set; } = "";
}
