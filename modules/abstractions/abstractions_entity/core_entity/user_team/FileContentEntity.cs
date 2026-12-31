namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 文件/内容规范记录 — 以 <see cref="ObjectId"/> 唯一标识，边界适配器一次性解析路径、MIME、扩展名并写入，
/// 内部消费者按 ID 经 <see cref="EntityResolver"/> 解析记录，不再跨层重复传递散装字符串字段。
/// </summary>
public sealed class FileContentEntity : Entity {
    /// <summary>获取规范化文件路径。</summary>
    public FilePath FilePath { get; }
    /// <summary>获取内容 MIME 类型（未识别时为空）。</summary>
    public MimeType? MimeType { get; }
    /// <summary>获取内容扩展名（未知时为空）。</summary>
    public FileExtension? Extension { get; }
    /// <summary>获取内容字节大小。</summary>
    public ByteSize Size { get; }

    /// <summary>构造文件/内容规范记录 — 入参为边界已解析的强类型值，构造阶段不重复解析字符串。</summary>
    public FileContentEntity(
        FilePath filePath,
        ByteSize size,
        MimeType? mimeType = null,
        FileExtension? extension = null,
        string? displayName = null,
        ObjectId sessionId = default,
        bool registerToSessionRouter = true)
        : base(ObjectType.File, sessionId, displayName ?? filePath.Value, registerToSessionRouter) {
        FilePath = filePath;
        MimeType = mimeType;
        Extension = extension;
        Size = size;
    }
}
