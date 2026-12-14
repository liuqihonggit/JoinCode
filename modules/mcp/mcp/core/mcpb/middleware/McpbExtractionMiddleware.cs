namespace McpClient.Mcpb;

/// <summary>
/// MCPB 解压中间件 — 安全解压 MCPB 包（含路径遍历检测、文件大小限制）
/// 缓存命中时跳过
/// </summary>
public sealed partial class McpbExtractionMiddleware : ServiceEntity, IMcpbMiddleware {

    /// <summary>
    /// 初始化 MCPB 解压中间件
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">日志记录器（可选）</param>
    public McpbExtractionMiddleware(IFileSystem fs, ILogger<McpbExtractionMiddleware>? logger = null) {
        _fs = fs;
        _logger = logger;
    }
    private readonly IFileSystem _fs;
    private readonly ILogger<McpbExtractionMiddleware>? _logger;

    private static readonly int MaxFileSizeBytes = FeatureFlagCatalog.GetInt("McpbExtractionMiddleware.MaxFileSizeBytes"); // yaml默认 512 * 1024 * 1024
    private static readonly int MaxTotalSizeBytes = FeatureFlagCatalog.GetInt("McpbExtractionMiddleware.MaxTotalSizeBytes"); // yaml默认 1024 * 1024 * 1024


    /// <summary>
    /// 执行解压中间件：缓存命中时跳过，否则安全解压 MCPB 包（含路径遍历检测、文件大小限制）
    /// </summary>
    /// <param name="context">MCPB 加载上下文</param>
    /// <param name="next">下一个中间件委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task InvokeAsync(McpbLoadContext context, MiddlewareDelegate<McpbLoadContext> next, CancellationToken ct) {
        if (context.IsCacheHit) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        var mcpbPath = context.LocalFilePath;
        var extractPath = context.ExtractPath;

        _logger?.LogInformation("解压 MCPB: {Path} -> {ExtractPath}", mcpbPath, extractPath);

        if (_fs.DirectoryExists(extractPath)) {
            try { _fs.DeleteDirectory(extractPath, true); } catch (Exception ex) { _logger?.LogDebug(ex, "MCPB 解压后清理目录失败: {Path}", extractPath); }
        }

        _fs.CreateDirectory(extractPath);
        await using var archiveStream = _fs.CreateStream(mcpbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await using var archive = new System.IO.Compression.ZipArchive(archiveStream, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: false);
        long totalExtractedSize = 0;

        foreach (var entry in archive.Entries) {
            ct.ThrowIfCancellationRequested();

            var destinationPath = Path.GetFullPath(Path.Combine(extractPath, entry.FullName));
            if (!destinationPath.StartsWith(extractPath, StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidOperationException($"[MCP022] 路径遍历检测: {entry.FullName}");
            }

            if (entry.Length > MaxFileSizeBytes) {
                throw new InvalidOperationException($"[MCP023] 文件过大: {entry.FullName} ({entry.Length} bytes)");
            }

            var entryDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(entryDir) && !_fs.DirectoryExists(entryDir)) {
                _fs.CreateDirectory(entryDir);
            }

            if (string.IsNullOrEmpty(entry.Name)) {
                continue;
            }

            await using var entryStream = entry.Open();
            await using var fileStream = _fs.CreateStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await entryStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);

            totalExtractedSize += _fs.GetFileLength(destinationPath);

            if (totalExtractedSize > MaxTotalSizeBytes) {
                throw new InvalidOperationException("[MCP016] 解压总大小超过限制");
            }
        }

        _logger?.LogInformation("MCPB 解压完成: {Count} 个文件", archive.Entries.Count);

        await next(context, ct).ConfigureAwait(false);
    }
}