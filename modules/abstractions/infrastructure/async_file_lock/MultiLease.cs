namespace AsyncFileLock;

/// <summary>
/// 多路径租约 — 一次持有多把文件租约时的唯一入口（当前仅 copy/move 使用）。
/// <para>
/// 按路径排序获取：任意两个调用方不论以什么顺序请求同一组路径，最终得到同一个获取顺序，
/// 因此不存在「各持一把、互相等对方」的循环等待。全仓只有这里会同时持有两把租约，
/// 所以第一处排序就是最后一处 —— 不要再在别处手写「先取 A 再取 B」。
/// </para>
/// <para>
/// 失败抛 <see cref="TimeoutException"/>（含失败路径），不返回结果对象：调用方没有
/// <c>Success</c> 可忘记检查。超时预算在整组之间共享，部分成功后按逆序回滚。
/// </para>
/// </summary>
internal sealed class MultiLease : IAsyncDisposable {
    /// <summary>
    /// 租约路径去重/排序的比较器 — 必须与底层文件系统一致：
    /// Windows 大小写不敏感可去重，Linux 上 /A 与 /a 是不同文件，必须各自持锁。
    /// </summary>
    internal static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IReadOnlyList<NamedMutexMailboxLock> _leases;
    private readonly ILogger? _logger;
    private int _disposed;

    private MultiLease(IReadOnlyList<NamedMutexMailboxLock> leases, ILogger? logger) {
        _leases = leases;
        _logger = logger;
    }

    /// <summary>按路径排序获取全部租约，任一失败则回滚已获取的部分并抛出。</summary>
    /// <param name="filePaths">要锁定的文件路径（顺序无关，内部会去重排序）</param>
    /// <param name="timeout">整组共享的获取超时</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="fs">业务文件所在的文件系统；租约文件写在同一处</param>
    /// <param name="logger">可选日志记录器</param>
    public static async Task<MultiLease> AcquireAsync(
        IReadOnlyList<string> filePaths,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        IFileSystem? fs = null,
        ILogger? logger = null) {
        var ordered = filePaths
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .OrderBy(p => p, PathComparer)
            .ToList();

        var acquired = new List<NamedMutexMailboxLock>(ordered.Count);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try {
            foreach (var filePath in ordered) {
                var remaining = timeout - watch.Elapsed;
                if (remaining <= TimeSpan.Zero) {
                    throw new TimeoutException($"租约在 {timeout.TotalSeconds}s 内未全部获取 '{filePath}'");
                }
                acquired.Add(await NamedMutexMailboxLock
                    .AcquireAsync(filePath, remaining, cancellationToken, logger, fs)
                    .ConfigureAwait(false));
            }
            return new MultiLease(acquired, logger);
        } catch {
            await ReleaseReversedAsync(acquired, logger).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>按获取的逆序释放全部租约。</summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        foreach (var lease in _leases.Reverse()) {
            try {
                await lease.DisposeAsync().ConfigureAwait(false);
            } catch (Exception ex) {
                // 释放失败的租约最终由 TTL 接管；这里不抛出，否则会掩盖调用方真正的错误
                _logger?.LogWarning(ex, "MultiLease: 释放租约失败 {Path}", lease.FilePath);
            }
        }
    }

    private static async Task ReleaseReversedAsync(IReadOnlyList<NamedMutexMailboxLock> leases, ILogger? logger) {
        foreach (var lease in leases.Reverse()) {
            try {
                await lease.DisposeAsync().ConfigureAwait(false);
            } catch (Exception ex) {
                logger?.LogWarning(ex, "MultiLease: 回滚租约失败 {Path}", lease.FilePath);
            }
        }
    }
}
