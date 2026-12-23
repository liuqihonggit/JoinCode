namespace Core.Memdir;

/// <summary>
/// 元记忆固定预算服务实现 — 规范路径 <c>{cwd}/{AppDataFolder}/MEMORY.md</c>。
/// 写侧硬校验：UTF-8 字节数超过 <see cref="MaxBytes"/> 直接失败并返回超出字节数，不触碰原文件。
/// </summary>
public sealed class MetaMemoryService : ServiceEntity, IMetaMemoryService {
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly IFileSystem _fs;

    /// <summary>构造元记忆服务。</summary>
    /// <param name="fs">文件系统抽象（提供当前工作目录与读写）。</param>
    public MetaMemoryService(IFileSystem fs) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
    }

    /// <inheritdoc />
    public int MaxBytes => MetaMemoryContract.GetMaxBytes();

    /// <inheritdoc />
    public string FilePath => MetaMemoryContract.ResolvePath(_fs.GetCurrentDirectory());

    /// <inheritdoc />
    public async Task<MetaMemorySnapshot> ReadSnapshotAsync(CancellationToken ct = default) {
        var maxBytes = MaxBytes;
        if (!_fs.FileExists(FilePath))
            return new MetaMemorySnapshot(false, string.Empty, 0, maxBytes, false);

        var content = await _fs.ReadAllTextAsync(FilePath, ct).ConfigureAwait(false);
        var byteCount = MetaMemoryContract.CountBytes(content);
        return new MetaMemorySnapshot(true, content, byteCount, maxBytes, byteCount > maxBytes);
    }

    /// <inheritdoc />
    public async Task<MetaMemoryWriteResult> WriteAsync(string content, CancellationToken ct = default) {
        content ??= string.Empty;
        var maxBytes = MaxBytes;
        var byteCount = MetaMemoryContract.CountBytes(content);
        var previousByteCount = _fs.FileExists(FilePath)
            ? MetaMemoryContract.CountBytes(await _fs.ReadAllTextAsync(FilePath, ct).ConfigureAwait(false))
            : 0;

        if (byteCount > maxBytes) {
            var message = $"元记忆写入失败：提交内容 {byteCount} 字节，超过固定预算 {maxBytes} 字节（超出 {byteCount - maxBytes} 字节）；未写入任何内容。请精简或合并条目后，把完整内容重新传给 {MemoryToolNameEnumConstants.MemoryMetaWrite}（整篇覆盖）。当前文件 {previousByteCount}/{maxBytes} 字节。";
            return new MetaMemoryWriteResult(false, byteCount, maxBytes, previousByteCount, message);
        }

        var path = FilePath;
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory) && !_fs.DirectoryExists(directory))
            _fs.CreateDirectory(directory);

        await _fs.WriteAllTextAsync(path, content, Utf8NoBom, ct).ConfigureAwait(false);
        var success = $"元记忆已写入：{byteCount}/{maxBytes} 字节（写入前 {previousByteCount} 字节），下一回合注入生效。";
        return new MetaMemoryWriteResult(true, byteCount, maxBytes, previousByteCount, success);
    }
}