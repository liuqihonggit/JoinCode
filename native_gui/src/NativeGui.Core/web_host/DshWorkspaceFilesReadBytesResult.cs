namespace JoinCode.Gui.WebHost;

/// <summary>workspaceFiles/readBytes 响应（data 走 multipart 二进制附件，JSON 中恒为 null 占位）</summary>
internal sealed class DshWorkspaceFilesReadBytesResult {
    /// <summary>字节起始偏移（v1 恒 0）</summary>
    public int Offset { get; set; }
    /// <summary>null 占位：真实字节由 result.attachments[path=["data"]] 的 Blob 部件回填</summary>
    public JsonElement? Data { get; set; }
    /// <summary>是否读到末尾</summary>
    public bool Eof { get; set; }
    /// <summary>绝对路径</summary>
    public string AbsolutePath { get; set; } = "";
    /// <summary>版本</summary>
    public string Version { get; set; } = "";
}
