namespace Infrastructure.IO;

/// <summary>
/// MCP 二进制内容持久化服务 — 对齐 TS mcpOutputStorage.ts
/// 将 MCP 工具返回的二进制内容（音频、PDF 等）写入磁盘，返回文件路径
/// 图片类型走 base64 内联路径（ImageBlock），不经过此服务
/// 静态辅助方法见 JoinCode.Abstractions.LLM.Chat.McpBinaryHelper
/// </summary>
public sealed partial class McpOutputStorage : ServiceEntity, JoinCode.Abstractions.LLM.Chat.IMcpOutputStorage {
    private readonly ILogger<McpOutputStorage>? _logger;
    private readonly IFileSystem _fs;
    private readonly string _baseDir;

    /// <summary>
    /// 构造 MCP 输出存储服务
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">可选日志记录器</param>
    public McpOutputStorage(IFileSystem fs, ILogger<McpOutputStorage>? logger = null) {
        _fs = fs;
        _logger = logger;
        _baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            AppDataConstants.AppDataFolder,
            "mcp-output");
    }

    /// <summary>
    /// 将二进制内容持久化到磁盘,返回包含路径/大小/扩展名的结果
    /// </summary>
    /// <param name="bytes">二进制内容</param>
    /// <param name="mimeType">可选 MIME 类型,用于推断扩展名</param>
    /// <param name="persistId">持久化标识,用于生成文件名</param>
    /// <returns>持久化成功时返回结果对象,失败时返回 null</returns>
    public async ValueTask<JoinCode.Abstractions.LLM.Chat.PersistBinaryResult?> PersistBinaryContent(byte[] bytes, MimeType? mimeType, PersistId persistId) {
        var ext = ExtensionForMimeType(mimeType);
        var dir = _baseDir;
        _fs.CreateDirectory(dir);

        var filename = $"{SanitizePersistId(persistId.Value)}.{ext.Value}";
        var filepath = Path.Combine(dir, filename);

        try {
            await _fs.WriteAllBytes(filepath, bytes).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogError(ex, "Failed to persist binary content to {Filepath}", filepath);
            return null;
        }

        _logger?.LogDebug("Persisted binary content to {Filepath}, size={Size}, ext={Ext}", filepath, bytes.Length, ext.Value);

        await using var createdRecord = new FileContentEntity(
            FilePath.From(filepath),
            ByteSize.FromBytes(bytes.Length),
            mimeType,
            ext,
            displayName: persistId.Value,
            registerToSessionRouter: false);
        var recordId = createdRecord.ObjectId;
#pragma warning disable JCC9305 // 借用来源：本次创建的规范记录正由 EntityResolver 注册表持有，此处仅按 ID 读取
        var record = EntityResolver.Resolve<FileContentEntity>(recordId);
#pragma warning restore JCC9305
        if (record is null) return null;

        return new JoinCode.Abstractions.LLM.Chat.PersistBinaryResult {
            Filepath = record.FilePath.Value,
            Size = (int)record.Size.Value,
            Ext = record.Extension ?? ext
        };
    }

    /// <summary>
    /// MIME 类型到扩展名映射 — 委托单数据源 MimeExtensionCatalog，未知类型用子类型作为扩展名回退
    /// </summary>
    private static FileExtension ExtensionForMimeType(MimeType? mimeType) {
        var mime = mimeType.GetValueOrDefault();
        if (mime.IsEmpty)
            return FileExtension.From("bin");
        if (MimeExtensionCatalog.TryGetExtension(mime.Value, out var catalogExt))
            return FileExtension.From(catalogExt);

        // 未知类型用子类型作为扩展名（如 application/x-custom → x-custom）
        var fallback = mime.Subtype.Replace('+', '-');
        return FileExtension.TryParse(fallback, out var parsed) ? parsed : FileExtension.From("bin");
    }

    private static string SanitizePersistId(string id) {
        var chars = id.ToCharArray();
        for (var i = 0; i < chars.Length; i++) {
            var c = chars[i];
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')
                continue;
            chars[i] = '_';
        }
        return new string(chars);
    }

}
