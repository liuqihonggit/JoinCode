namespace Core.Memdir;

/// <summary>
/// 元记忆固定预算服务实现 — 规范路径 <c>{cwd}/{AppDataFolder}/MEMORY.md</c>。
/// 写侧硬校验：Unicode 字符数超过 <see cref="MaxChars"/> 直接失败并返回超出字符数，不触碰原文件。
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
    public int MaxChars => MetaMemoryContract.GetMaxChars();

    /// <inheritdoc />
    public string FilePath => MetaMemoryContract.ResolvePath(_fs.GetCurrentDirectory());

    /// <inheritdoc />
    public async Task<MetaMemorySnapshot> ReadSnapshotAsync(CancellationToken ct = default) {
        var maxChars = MaxChars;
        if (!_fs.FileExists(FilePath))
            return new MetaMemorySnapshot(false, string.Empty, 0, maxChars, false);

        var content = await _fs.ReadAllTextAsync(FilePath, ct).ConfigureAwait(false);
        var charCount = MetaMemoryContract.CountChars(content);
        return new MetaMemorySnapshot(true, content, charCount, maxChars, charCount > maxChars);
    }

    /// <inheritdoc />
    public async Task<MetaMemoryWriteResult> WriteAsync(string content, CancellationToken ct = default) {
        content ??= string.Empty;
        var maxChars = MaxChars;
        var charCount = MetaMemoryContract.CountChars(content);
        var previousCharCount = _fs.FileExists(FilePath)
            ? MetaMemoryContract.CountChars(await _fs.ReadAllTextAsync(FilePath, ct).ConfigureAwait(false))
            : 0;

        if (charCount > maxChars) {
            var message = $"元记忆写入失败：提交内容 {charCount} 字符，超过固定预算 {maxChars} 字符（超出 {charCount - maxChars} 字符）；未写入任何内容。请精简或合并条目后，把完整内容重新传给 {MemoryToolNameEnumConstants.MemoryMetaWrite}（整篇覆盖）。当前文件 {previousCharCount}/{maxChars} 字符。";
            return new MetaMemoryWriteResult(false, charCount, maxChars, previousCharCount, message);
        }

        var path = FilePath;
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory) && !_fs.DirectoryExists(directory))
            _fs.CreateDirectory(directory);

        await _fs.WriteAllTextAsync(path, content, Utf8NoBom, ct).ConfigureAwait(false);
        await MemoryTimestampLedger.TryRecordAsync(_fs, _fs.GetCurrentDirectory(), path, "meta", ct: ct).ConfigureAwait(false);
        var success = $"元记忆已写入：{charCount}/{maxChars} 字符（写入前 {previousCharCount} 字符），下一回合注入生效。";
        return new MetaMemoryWriteResult(true, charCount, maxChars, previousCharCount, success);
    }
}