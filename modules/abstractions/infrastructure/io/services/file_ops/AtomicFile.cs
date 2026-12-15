namespace IO;

/// <summary>
/// 文件内容快照 — 读路径的唯一形态。
/// </summary>
/// <param name="Text">完整文本内容</param>
/// <param name="Encoding">检测到的编码</param>
/// <param name="HasCrlf">是否包含 CRLF 行尾</param>
internal sealed record FileSnapshot(string Text, Encoding Encoding, bool HasCrlf) {
    /// <summary>文件不存在时的空快照。</summary>
    public static FileSnapshot Empty { get; } = new(string.Empty, Encoding.UTF8, false);
}

/// <summary>
/// 原子文件操作 — 「取租约 → 临时文件 → rename」的唯一实现。
/// <para>
/// 收口前该模式在 FileWriter / FileEditor / ThrottledFileService 中共 9 处租约获取点，
/// 每处自带超时与错误处理；漏改一处就会出现 TASK160 那类自锁。
/// 现在文件服务只有两处取租约入口：单路径（<see cref="LeaseAsync"/>）与 copy/move 的双路径
/// （<see cref="LeasePairAsync"/>，由 <see cref="MultiLease"/> 排序后获取）。
/// </para>
/// <para>
/// 读路径同样持租约：实测 Windows 上 rename 覆盖一个被打开的文件会返回
/// ACCESS_DENIED（即使读句柄声明了 <see cref="FileShare.Delete"/>），
/// 所以「读者不加锁、只靠原子替换」不成立，读者必须与写者互斥。
/// </para>
/// </summary>
internal static class AtomicFile {
    /// <summary>无 BOM 的 UTF-8 — 新建文件的默认编码。
    /// <para>Encoding.UTF8 带 BOM（EF BB BF），新文件会写入 3 字节 BOM，
    /// 破坏 JSON 解析、代码编译等依赖文件首字节的逻辑。</para>
    /// </summary>
    internal static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>租约等待上限 — 测试环境 5s，生产 30s；全仓唯一出处。</summary>
    internal static TimeSpan LeaseTimeout => TestEnvironmentDetector.IsTestEnvironment
        ? FeatureFlagCatalog.GetTimeSpan("AtomicFile.DurationMs")
        : FeatureFlagCatalog.GetTimeSpan("AtomicFile.Duration1Ms");

    /// <summary>读取完整快照；文件不存在返回 <see cref="FileSnapshot.Empty"/>。</summary>
    internal static async Task<FileSnapshot> ReadSnapshotAsync(IFileSystem fs, string path, CancellationToken ct) {
        if (!fs.FileExists(path)) return FileSnapshot.Empty;

        await using var lease = await LeaseAsync(fs, path, "INF016", ct).ConfigureAwait(false);
        if (!fs.FileExists(path)) return FileSnapshot.Empty;

        try {
            var encoding = await FileEncodingDetector.DetectFromFileAsync(path, fs, ct).ConfigureAwait(false);
            await using var stream = fs.CreateStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, encoding);
            var text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
            return new FileSnapshot(text, encoding, text.Contains("\r\n", StringComparison.Ordinal));
        } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            // 持租约期间仍可能被外部进程删除，按空快照处理
            return FileSnapshot.Empty;
        }
    }

    /// <summary>原子写入：持租约写临时文件，再 rename 覆盖目标。失败清理临时文件。</summary>
    internal static async Task WriteAsync(IFileSystem fs, string path, string content, Encoding encoding, CancellationToken ct) {
        await using var lease = await LeaseAsync(fs, path, "INF017", ct).ConfigureAwait(false);

        var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            await fs.WriteAllTextAsync(tempPath, content, encoding, ct).ConfigureAwait(false);
            fs.MoveFile(tempPath, path, overwrite: true);
        } catch {
            if (fs.FileExists(tempPath)) fs.DeleteFile(tempPath);
            throw;
        }
    }

    /// <summary>持租约删除；文件本就不存在返回 false。</summary>
    internal static async Task<bool> DeleteAsync(IFileSystem fs, string path, CancellationToken ct) {
        if (!fs.FileExists(path)) return false;

        await using var lease = await LeaseAsync(fs, path, "INF018", ct).ConfigureAwait(false);
        if (!fs.FileExists(path)) return false;
        fs.DeleteFile(path);
        return true;
    }

    /// <summary>持源/目标双租约复制（覆盖目标）。</summary>
    internal static async Task CopyAsync(IFileSystem fs, string source, string dest, CancellationToken ct) {
        await using var leases = await LeasePairAsync(fs, source, dest, "INF019", ct).ConfigureAwait(false);
        fs.CopyFile(source, dest, overwrite: true);
    }

    /// <summary>持源/目标双租约移动（覆盖目标）。</summary>
    internal static async Task MoveAsync(IFileSystem fs, string source, string dest, CancellationToken ct) {
        await using var leases = await LeasePairAsync(fs, source, dest, "INF020", ct).ConfigureAwait(false);
        fs.MoveFile(source, dest, overwrite: true);
    }

    /// <summary>
    /// 取单文件租约；超时转成带错误码的 <see cref="TimeoutException"/>（错误码是文件服务对上层契约）。
    /// <para>同链重入的 <see cref="InvalidOperationException"/> 原样冒泡 —— 那是调用方写错了嵌套，不是超时。</para>
    /// </summary>
    private static async Task<NamedMutexMailboxLock> LeaseAsync(
        IFileSystem fs,
        string path,
        string code,
        CancellationToken ct) {
        try {
            return await NamedMutexMailboxLock.AcquireAsync(path, LeaseTimeout, ct, fs: fs).ConfigureAwait(false);
        } catch (TimeoutException ex) {
            throw new TimeoutException($"[{code}] 获取锁超时: {path}", ex);
        }
    }

    /// <summary>取源/目标双租约；获取顺序由 <see cref="MultiLease"/> 统一排序，调用方顺序无关。</summary>
    private static async Task<MultiLease> LeasePairAsync(
        IFileSystem fs,
        string source,
        string dest,
        string code,
        CancellationToken ct) {
        try {
            return await MultiLease.AcquireAsync([source, dest], LeaseTimeout, ct, fs).ConfigureAwait(false);
        } catch (TimeoutException ex) {
            throw new TimeoutException($"[{code}] 获取锁超时: {source} -> {dest}", ex);
        }
    }
}
