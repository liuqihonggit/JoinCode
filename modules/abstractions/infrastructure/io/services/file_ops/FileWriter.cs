namespace IO;

/// <summary>
/// 文件写入服务 - 提供文件写入、删除功能
/// <para>
/// 加锁与原子替换统一走 <see cref="AtomicFile"/>：本类只负责校验、编码选择与结果组装，
/// 不再各自实现「取租约 → 临时文件 → rename」。
/// </para>
/// </summary>
public sealed class FileWriter {
    private readonly IFileSystem _fs;
    private readonly ILogger? _logger;
    private readonly FileOperationConfig _config;

    /// <summary>
    /// 构造文件写入器
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="config">文件操作配置</param>
    /// <param name="logger">可选日志记录器</param>
    public FileWriter(IFileSystem fs, FileOperationConfig config, ILogger? logger = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger;
    }

    /// <summary>
    /// 写入文件内容
    /// </summary>
    public async Task<FileWriteResult> WriteFileAsync(
        string filePath,
        string content,
        CancellationToken cancellationToken = default) {
        if (content.Length > _config.MaxWriteSize.Value) {
            return FileWriteResult.FailureResult(filePath, $"内容太大 ({content.Length} 字节, 最大 {_config.MaxWriteSize.Value} 字节)");
        }

        var normalizedPath = FileSystemPathNormalizer.Normalize(_fs, filePath);

        try {
            var operation = _fs.FileExists(normalizedPath) ? "update" : "create";
            string? originalContent = null;
            Encoding? fileEncoding = null;

            if (operation == "update") {
                var snapshot = await AtomicFile.ReadSnapshotAsync(_fs, normalizedPath, cancellationToken).ConfigureAwait(false);
                originalContent = snapshot.Text;
                fileEncoding = snapshot.Encoding;
            }

            // 确保目录存在
            var directory = Path.GetDirectoryName(normalizedPath);
            DirectoryHelper.EnsureDirectoryExists(_fs, directory);

            // 对齐 TS: writeTextContent — 保持原始编码写入
            await AtomicFile.WriteAsync(_fs, normalizedPath, content, fileEncoding ?? AtomicFile.Utf8NoBom, cancellationToken).ConfigureAwait(false);

            _logger?.LogInformation("文件已写入: {FilePath} (操作: {Operation})", normalizedPath, operation);

            // 生成 structuredPatch — 对齐 TS FileWriteTool: 更新时生成 patch，创建时为空
            var patch = operation == "update" && originalContent is not null
                ? StructuredPatchGenerator.Generate(normalizedPath, originalContent, content, cancellationToken: cancellationToken)
                : [];

            return FileWriteResult.SuccessResult(normalizedPath, content, operation, originalContent, patch);
        } catch (OperationCanceledException) {
            // 取消是正常路径（/clear 释放上下文、进程退出时的后台落盘），
            // 不能按「写入失败」打错误栈——用户会以为命令坏了
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "写入文件失败: {FilePath}", normalizedPath);
            var diagnostic = ToolDiagnostic.Create("WriteFailed",
                $"写入文件失败: {ex.Message}",
                [new DiagnosticDetail("filePath", normalizedPath), new DiagnosticDetail("exceptionType", ex.GetType().Name)],
                ["检查文件权限、是否被其他进程锁定、磁盘空间是否充足。"]);
            return FileWriteResult.FailureResult(normalizedPath, diagnostic);
        }
    }

    /// <summary>
    /// 删除文件
    /// </summary>
    public async Task<bool> DeleteFileAsync(
        string filePath,
        CancellationToken cancellationToken = default) {
        var normalizedPath = FileSystemPathNormalizer.Normalize(_fs, filePath);

        try {
            var deleted = await AtomicFile.DeleteAsync(_fs, normalizedPath, cancellationToken).ConfigureAwait(false);
            if (deleted) {
                _logger?.LogInformation("文件已删除: {FilePath}", normalizedPath);
            }
            return deleted;
        } catch (Exception ex) {
            _logger?.LogError(ex, "删除文件失败: {FilePath}", normalizedPath);
            return false;
        }
    }

    /// <summary>
    /// 复制文件
    /// </summary>
    public async Task<bool> CopyFileAsync(string sourcePath, string destPath, bool overwrite = false, CancellationToken cancellationToken = default) {
        var normalizedSource = FileSystemPathNormalizer.Normalize(_fs, sourcePath);
        var normalizedDest = FileSystemPathNormalizer.Normalize(_fs, destPath);

        try {
            if (!_fs.FileExists(normalizedSource)) {
                return false;
            }

            var destDir = Path.GetDirectoryName(normalizedDest);
            if (!string.IsNullOrEmpty(destDir) && !_fs.DirectoryExists(destDir)) {
                _fs.CreateDirectory(destDir);
            }

            await AtomicFile.CopyAsync(_fs, normalizedSource, normalizedDest, cancellationToken).ConfigureAwait(false);
            return true;
        } catch (Exception ex) {
            _logger?.LogError(ex, "复制文件失败: {Source} -> {Dest}", normalizedSource, normalizedDest);
            return false;
        }
    }

    /// <summary>
    /// 移动文件
    /// </summary>
    public async Task<bool> MoveFileAsync(string sourcePath, string destPath, bool overwrite = false, CancellationToken cancellationToken = default) {
        var normalizedSource = FileSystemPathNormalizer.Normalize(_fs, sourcePath);
        var normalizedDest = FileSystemPathNormalizer.Normalize(_fs, destPath);

        try {
            if (!_fs.FileExists(normalizedSource)) {
                return false;
            }

            var destDir = Path.GetDirectoryName(normalizedDest);
            if (!string.IsNullOrEmpty(destDir) && !_fs.DirectoryExists(destDir)) {
                _fs.CreateDirectory(destDir);
            }

            await AtomicFile.MoveAsync(_fs, normalizedSource, normalizedDest, cancellationToken).ConfigureAwait(false);
            return true;
        } catch (Exception ex) {
            _logger?.LogError(ex, "移动文件失败: {Source} -> {Dest}", normalizedSource, normalizedDest);
            return false;
        }
    }

    /// <summary>
    /// 创建符号链接
    /// </summary>
    public bool CreateSymbolicLink(string linkPath, string targetPath) {
        var normalizedLink = FileSystemPathNormalizer.Normalize(_fs, linkPath);
        var normalizedTarget = FileSystemPathNormalizer.Normalize(_fs, targetPath);

        try {
            if (_fs.DirectoryExists(normalizedTarget) || _fs.FileExists(normalizedTarget)) {
                if (_fs.DirectoryExists(normalizedTarget)) {
                    Directory.CreateSymbolicLink(normalizedLink, normalizedTarget);
                } else {
                    File.CreateSymbolicLink(normalizedLink, normalizedTarget);
                }
                return true;
            }
            return false;
        } catch (Exception ex) {
            _logger?.LogError(ex, "创建符号链接失败: {Link} -> {Target}", normalizedLink, normalizedTarget);
            return false;
        }
    }

}
