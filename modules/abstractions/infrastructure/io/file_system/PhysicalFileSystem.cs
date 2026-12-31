namespace IO.FileSystem;

/// <summary>
/// 物理文件系统实现 — 直接委托给 System.IO.File / System.IO.Directory
/// </summary>
public sealed partial class PhysicalFileSystem : ServiceEntity, IFileSystem {
    /// <summary>真实磁盘跨进程可见 — 文件租约需要跨进程互斥。</summary>
    public bool IsProcessShared => true;

    // === File 写操作 ===
    // 统一原则：所有写操作用 FileShare.ReadWrite，允许并发读取者，避免跨进程/同进程读-写冲突。写-写互斥由调用方的原子文件租约保护。

    // 对齐 File.WriteAllText 默认行为：无 BOM 的 UTF-8。
    // Encoding.UTF8 带 BOM（preamble=EF BB BF），StreamWriter 会在 Flush 时写入 BOM，
    // 导致写空字符串实际写入 3 字节，破坏依赖文件大小判断的逻辑（如 PdfPageRenderer 的 empty 检查）。
    private static readonly Encoding s_utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// 文件编辑 Actor — 串行化所有 EditFileAsync 调用，消除 per-path AsyncLock — TASK001
    /// </summary>
    private readonly EditFileActor _editActor;

    /// <summary>
    /// 初始化物理文件系统及编辑 Actor
    /// </summary>
    public PhysicalFileSystem() => _editActor = new EditFileActor(this);

    /// <inheritdoc />
    public override async ValueTask DisposeAsync() {
        await _editActor.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default) {
        await WriteAllTextWithShareAsync(path, contents, s_utf8NoBom, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task WriteAllTextAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken = default) {
        await WriteAllTextWithShareAsync(path, contents, encoding, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask WriteAllText(string path, string contents)
        => await WriteAllTextWithShare(path, contents, s_utf8NoBom).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask WriteAllText(string path, string contents, Encoding encoding)
        => await WriteAllTextWithShare(path, contents, encoding).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken = default) {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        await stream.WriteAsync(bytes.AsMemory(0, bytes.Length), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask WriteAllBytes(string path, byte[] bytes) {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        await stream.WriteAsync(bytes.AsMemory(0, bytes.Length), CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task AppendAllTextAsync(string path, string contents, CancellationToken cancellationToken = default) {
        await AppendAllTextWithShareAsync(path, contents, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AppendAllText(string path, string contents) {
        await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(contents.AsMemory(), CancellationToken.None).ConfigureAwait(false);
        await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // === File 读操作 ===
    // 统一原则：所有读操作用 FileShare.ReadWrite，允许并发写入者，避免跨进程/同进程读-写冲突。

    /// <inheritdoc />
    public async Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) {
        return await ReadAllTextWithShareAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> ReadAllTextAsync(string path, Encoding encoding, CancellationToken cancellationToken = default) {
        return await ReadAllTextWithShareAsync(path, encoding, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<string> ReadAllText(string path)
        => await ReadAllTextWithShare(path, Encoding.UTF8).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> ReadAllText(string path, Encoding encoding)
        => await ReadAllTextWithShare(path, encoding).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<string[]> ReadAllLinesAsync(string path, CancellationToken cancellationToken = default) {
        return await ReadAllLinesWithShareAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public string[] ReadAllLines(string path) {
        using var reader = MappedFileReader.Open(path);
        var content = reader.ReadToEnd();
        var contentSpan = content.AsSpan();
        var ranges = LineSpanIndexer.BuildLineRanges(contentSpan);
        var lines = new string[ranges.Count];
        for (var i = 0; i < ranges.Count; i++) {
            var (start, length) = ranges[i];
            lines[i] = new string(contentSpan.Slice(start, length));
        }
        return lines;
    }

    /// <inheritdoc />
    public async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken = default) {
        // Pre-size from the file length and read once: avoids MemoryStream growth plus
        // the final ToArray double copy (and the extra 2x managed buffer for large files).
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var length = checked((int)stream.Length);
        if (length == 0) return Array.Empty<byte>();
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    /// <inheritdoc />
    public ValueTask<byte[]> ReadAllBytes(string path) {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var length = checked((int)stream.Length);
        if (length == 0) return new ValueTask<byte[]>(Array.Empty<byte>());
        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        return new ValueTask<byte[]>(bytes);
    }

    // === File 原子编辑 ===

    /// <inheritdoc />
    public async Task<T> EditFileAsync<T>(string path, Func<byte[], CancellationToken, Task<EditFileTransformResult<T>>> transform, CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<object?>();
        Func<byte[], CancellationToken, Task<EditFileTransformResult<object?>>> wrapped = async (bytes, ct) => {
            var (newContent, result) = await transform(bytes, ct).ConfigureAwait(false);
            return new EditFileTransformResult<object?>(newContent, (object?)result);
        };
        _editActor.Tell(new EditFileCmd(path, wrapped, reply));
        var replyResult = await _editActor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
        return replyResult is null ? throw new InvalidOperationException("EditActor reply was null") : (T)replyResult;
    }

    // === File 存在/删除/移动/复制 ===

    /// <inheritdoc />
    public bool FileExists(string path)
        => File.Exists(path);

    /// <inheritdoc />
    public void DeleteFile(string path)
        => File.Delete(path);

    /// <inheritdoc />
    public void MoveFile(string sourcePath, string destPath, bool overwrite = false)
        => File.Move(sourcePath, destPath, overwrite);

    /// <inheritdoc />
    public void CopyFile(string sourcePath, string destPath, bool overwrite = false)
        => File.Copy(sourcePath, destPath, overwrite);

    // === File 流操作 ===

    /// <inheritdoc />
    public Stream OpenRead(string path)
        => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    /// <inheritdoc />
    public IMemoryMappedRead OpenMemoryMappedRead(string path)
        => PhysicalMemoryMappedRead.Open(path);

    /// <inheritdoc />
    public Stream Open(string path, FileMode mode)
        => new FileStream(path, mode, FileAccess.ReadWrite, FileShare.ReadWrite);

    /// <inheritdoc />
    public Stream CreateStream(string path, FileMode mode, FileAccess access, FileShare share)
        => new FileStream(path, mode, access, share);

    // === File 时间戳 ===

    /// <inheritdoc />
    public DateTime GetLastWriteTime(string path)
        => File.GetLastWriteTime(path);

    /// <inheritdoc />
    public DateTime GetLastWriteTimeUtc(string path)
        => File.GetLastWriteTimeUtc(path);

    /// <inheritdoc />
    public DateTime GetCreationTime(string path)
        => File.GetCreationTime(path);

    /// <inheritdoc />
    public DateTime GetCreationTimeUtc(string path)
        => File.GetCreationTimeUtc(path);

    /// <inheritdoc />
    public long GetFileLength(string path)
        => new FileInfo(path).Length;

    /// <inheritdoc />
    public FileAttributes GetFileAttributes(string path)
        => File.GetAttributes(path);

    // === Directory 操作 ===

    /// <inheritdoc />
    public bool DirectoryExists(string path)
        => Directory.Exists(path);

    /// <inheritdoc />
    public DirectoryInfo CreateDirectory(string path)
        => Directory.CreateDirectory(path);

    /// <inheritdoc />
    public void DeleteDirectory(string path, bool recursive = false)
        => Directory.Delete(path, recursive);

    /// <inheritdoc />
    public string[] GetFiles(string path, string searchPattern, SearchOption searchOption)
        => Directory.GetFiles(path, searchPattern, searchOption);

    /// <inheritdoc />
    public string[] GetDirectories(string path, string searchPattern, SearchOption searchOption)
        => Directory.GetDirectories(path, searchPattern, searchOption);

    /// <inheritdoc />
    public IEnumerable<string> EnumerateFiles(string path, string searchPattern, SearchOption searchOption)
        => Directory.EnumerateFiles(path, searchPattern, searchOption);

    /// <inheritdoc />
    public IEnumerable<string> EnumerateDirectories(string path, string searchPattern, SearchOption searchOption)
        => Directory.EnumerateDirectories(path, searchPattern, searchOption);

    /// <inheritdoc />
    public void MoveDirectory(string sourceDir, string destDir)
        => Directory.Move(sourceDir, destDir);

    /// <inheritdoc />
    public DateTime GetDirectoryLastWriteTimeUtc(string path)
        => Directory.GetLastWriteTimeUtc(path);

    /// <inheritdoc />
    public void SetDirectoryLastWriteTimeUtc(string path, DateTime utcTime)
        => Directory.SetLastWriteTimeUtc(path, utcTime);

    /// <inheritdoc />
    public string? GetParentPath(string path) {
        var dir = Directory.GetParent(path);
        return dir?.FullName;
    }

    /// <inheritdoc />
    public string GetDirectoryName(string path)
        => new DirectoryInfo(path).Name;

    // === Path / 环境 ===

    /// <inheritdoc />
    public string GetCurrentDirectory()
        => Directory.GetCurrentDirectory();

    /// <inheritdoc />
    public void SetCurrentDirectory(string path)
        => Directory.SetCurrentDirectory(path);

    /// <inheritdoc />
    public string GetFullPath(string path)
        => Path.GetFullPath(path);

    /// <inheritdoc />
    public string CombinePath(params string[] paths)
        => Path.Combine(paths);

    // === Watch ===

    /// <inheritdoc />
    public IFileSystemWatcher Watch(string path, string filter = "*.*")
        => new PhysicalFileSystemWatcher(path, filter);

    // === 跨进程安全的文件 I/O ===
    // 所有辅助方法统一用 FileShare.ReadWrite，允许并发读写，避免跨进程/同进程读-写冲突。

    /// <summary>
    /// 异步写入全部文本 — FileShare.ReadWrite 允许并发读取者
    /// </summary>
    private static async ValueTask WriteAllTextWithShare(string path, string contents, Encoding encoding) {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        await using var writer = new StreamWriter(stream, encoding);
        await writer.WriteAsync(contents.AsMemory(), CancellationToken.None).ConfigureAwait(false);
        await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// 异步写入全部文本 — FileShare.ReadWrite 允许并发读取者
    /// </summary>
    private static async Task WriteAllTextWithShareAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken) {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        await using var writer = new StreamWriter(stream, encoding);
        await writer.WriteAsync(contents.AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 异步读取全部文本 — UTF-8 用 mmap 零拷贝，其他编码走 StreamReader
    /// </summary>
    private static async ValueTask<string> ReadAllTextWithShare(string path, Encoding encoding) {
        if (encoding is UTF8Encoding) {
            using var mmapReader = MappedFileReader.Open(path);
            return mmapReader.ReadToEnd();
        }
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, encoding);
        return await reader.ReadToEndAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// 追加写入 — FileShare.ReadWrite 允许并发读取者
    /// </summary>
    private static async Task AppendAllTextWithShareAsync(string path, string contents, CancellationToken cancellationToken) {
        await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(contents.AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 读取全部文本 — UTF-8 用 mmap 零拷贝，其他编码走 StreamReader
    /// </summary>
    private static Task<string> ReadAllTextWithShareAsync(string path, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        using var reader = MappedFileReader.Open(path);
        return Task.FromResult(reader.ReadToEnd());
    }

    /// <summary>
    /// 读取全部文本（指定编码）— UTF-8 用 mmap 零拷贝，其他编码走 StreamReader
    /// </summary>
    private static Task<string> ReadAllTextWithShareAsync(string path, Encoding encoding, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        if (encoding is UTF8Encoding) {
            using var reader = MappedFileReader.Open(path);
            return Task.FromResult(reader.ReadToEnd());
        }
        return ReadAllTextWithShareAsyncCore(path, encoding, cancellationToken);
    }

    /// <summary>
    /// 非 UTF-8 编码的异步读取实现
    /// </summary>
    private static async Task<string> ReadAllTextWithShareAsyncCore(string path, Encoding encoding, CancellationToken cancellationToken) {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, encoding);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 读取所有行 — UTF-8 用 mmap + LineSpanIndexer 零分配行遍历
    /// </summary>
    private static Task<string[]> ReadAllLinesWithShareAsync(string path, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        using var reader = MappedFileReader.Open(path);
        var content = reader.ReadToEnd();
        var contentSpan = content.AsSpan();
        var ranges = LineSpanIndexer.BuildLineRanges(contentSpan);
        var lines = new string[ranges.Count];
        for (var i = 0; i < ranges.Count; i++) {
            var (start, length) = ranges[i];
            lines[i] = new string(contentSpan.Slice(start, length));
        }
        return Task.FromResult(lines);
    }

    /// <summary>
    /// 物理文件编辑 Actor — 串行化 EditFileAsync 读-改-写事务，消除 per-path AsyncLock — TASK001
    /// </summary>
    private sealed class EditFileActor : ActorBase<EditFileCmd, Unit> {
        private readonly PhysicalFileSystem _owner;

        /// <summary>
        /// 初始化 <see cref="EditFileActor"/> 的新实例。
        /// </summary>
        /// <param name="owner">所属的物理文件系统。</param>
        public EditFileActor(PhysicalFileSystem owner) : base() => _owner = owner;

        /// <summary>Ask 模式等待回复 — 暴露 protected AskAwait 供 PhysicalFileSystem 调用</summary>
        public async Task<object?> AskReplyAsync(TaskCompletionSource<object?> tcs, CancellationToken ct = default)
            => await base.AskAwait(tcs, ct).ConfigureAwait(false);

        protected override void Handle(EditFileCmd cmd, CancellationToken ct) {
            RegisterInFlight(HandleAsyncImpl(cmd, ct).AsTask());
        }

        private async ValueTask HandleAsyncImpl(EditFileCmd cmd, CancellationToken ct) {
            try {
                var bytes = await _owner.ReadAllBytesAsync(cmd.Path, ct).ConfigureAwait(false);
                var (newContent, result) = await cmd.Transform(bytes, ct).ConfigureAwait(false);
                if (newContent is not null)
                    await _owner.WriteAllBytesAsync(cmd.Path, newContent, ct).ConfigureAwait(false);
                cmd.Reply.SetResult(result);
            } catch (OperationCanceledException) { throw; } catch (Exception ex) { cmd.Reply.SetException(ex); }
        }
    }
}