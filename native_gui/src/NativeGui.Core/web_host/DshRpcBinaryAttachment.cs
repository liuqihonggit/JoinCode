namespace JoinCode.Gui.WebHost;

/// <summary>一元响应中的二进制附件（path 指向 value 内 null 占位字段）</summary>
internal sealed class DshRpcBinaryAttachment(string[] path, byte[] bytes) {
    /// <summary>在 value 中的字段路径（如 ["data"]）</summary>
    public string[] Path { get; } = path;
    /// <summary>原始字节</summary>
    public byte[] Bytes { get; } = bytes;
}
