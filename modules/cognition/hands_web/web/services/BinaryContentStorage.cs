namespace Services.Web;

/// <summary>
/// 二进制内容持久化 — 对齐TS版 mcpOutputStorage.ts 的 persistBinaryContent
/// 将二进制响应（PDF、图片等）的原始字节保存到 ~/.jcc/sessions/{sessionId}/tool-results/{persistId}.{ext}
/// </summary>
public sealed partial class BinaryContentStorage : ServiceEntity, IBinaryContentStorage {
    private readonly ILogger<BinaryContentStorage>? _logger;
    private readonly IClockService _clock;
    private readonly IFileSystem _fs;

    /// <summary>
    /// 初始化 <see cref="BinaryContentStorage"/> 实例。
    /// </summary>
    /// <param name="fs">文件系统抽象，用于写入持久化文件。</param>
    /// <param name="logger">可选的日志记录器。</param>
    /// <param name="clock">可选的时钟服务，用于生成持久化 ID 时间戳。</param>
    public BinaryContentStorage(IFileSystem fs, ILogger<BinaryContentStorage>? logger = null, IClockService? clock = null) {
        ArgumentNullException.ThrowIfNull(fs);
        _fs = fs;
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
    }

    /// <summary>
    /// 持久化二进制内容到文件
    /// 对齐TS版: persistBinaryContent(bytes, mimeType, persistId)
    /// </summary>
    /// <param name="bytes">原始字节</param>
    /// <param name="mimeType">MIME类型</param>
    /// <param name="persistId">持久化ID，格式: webfetch-{timestamp}-{random}</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>持久化结果（路径+大小+扩展名，或错误信息）</returns>
    public async Task<BinaryPersistResult> PersistAsync(
        byte[] bytes,
        MimeType? mimeType,
        PersistId persistId,
        CancellationToken cancellationToken = default) {
        var ext = MimeTypeExtensionMapper.GetExtension(mimeType.GetValueOrDefault());
        var directory = GetToolResultsDirectory();
        var fileName = $"{persistId.Value}.{ext.Value}";
        var filePath = Path.Combine(directory, fileName);

        try {
            DirectoryHelper.EnsureDirectoryExists(_fs, directory);
            await _fs.WriteAllBytesAsync(filePath, bytes, cancellationToken).ConfigureAwait(false);

            _logger?.LogDebug("二进制内容已持久化: {Path}, Size={Size}, Ext={Ext}", filePath, bytes.Length, ext.Value);

            await using var createdRecord = new FileContentEntity(
                FilePath.From(filePath),
                ByteSize.FromBytes(bytes.Length),
                mimeType,
                ext,
                displayName: persistId.Value,
                registerToSessionRouter: false);
            var recordId = createdRecord.ObjectId;
#pragma warning disable JCC9305 // 借用来源：本次创建的规范记录正由 EntityResolver 注册表持有，此处仅按 ID 读取
            var record = EntityResolver.Resolve<FileContentEntity>(recordId);
#pragma warning restore JCC9305
            if (record is null) {
                return new BinaryPersistResult { Error = "文件内容规范记录解析失败" };
            }

            return new BinaryPersistResult {
                FilePath = record.FilePath.Value,
                Size = (int)record.Size.Value,
                Extension = record.Extension ?? ext
            };
        } catch (Exception ex) {
            _logger?.LogError(ex, "二进制内容持久化失败: {Path}", filePath);
            return new BinaryPersistResult {
                Error = ex.Message
            };
        }
    }

    /// <summary>
    /// 生成持久化ID — 对齐TS版: webfetch-{timestamp}-{random6chars}
    /// </summary>
    /// <returns>格式为 webfetch-{毫秒时间戳}-{6位随机十六进制} 的持久化 ID。</returns>
    public string GeneratePersistId() {
        var timestamp = _clock.GetUtcNowOffset().ToUnixTimeMilliseconds();
        var random = Random.Shared.Next(0, 0x1000000).ToString("x6")[..6];
        return $"webfetch-{timestamp}-{random}";
    }

    /// <summary>
    /// 获取工具结果目录 — 对齐TS版 getToolResultsDir
    /// 路径: ~/.jcc/sessions/{sessionId}/tool-results/
    /// sessionId 从 SubAgentContext.Current 获取（AsyncLocal），无上下文时回退到 "shared"
    /// </summary>
    private string GetToolResultsDirectory() {
        var contextSessionId = SubAgentContext.Current?.SessionId;
        var sessionId = contextSessionId is { IsEmpty: false } ? contextSessionId.Value.Value : global::Core.Utils.SessionIdFactory.DefaultSessionId;
        var safeId = sessionId.Replace('/', '_').Replace('\\', '_');
        return Path.Combine(AppDataConstants.Paths.SessionsDirectory, safeId, AppDataConstants.ToolResultsFolderName);
    }
}