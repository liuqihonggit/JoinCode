namespace AsyncFileLock;

/// <summary>
/// 批量文件锁，确保原子性获取多个文件的锁，防止死锁
/// </summary>
public sealed class BatchLock : IAsyncDisposable {
    private readonly IReadOnlyList<FileLock> _locks;
    private readonly LeaseFlowNode? _flow;
    private int _disposed;

    /// <summary>
    /// 已锁定的文件路径列表
    /// </summary>
    public IReadOnlyList<string> FilePaths { get; }

    /// <summary>
    /// 内部构造函数 — 由 FileLockService.AcquireBatchAsync 在成功获取所有锁后调用
    /// </summary>
    /// <param name="locks">已获取的文件锁列表</param>
    /// <param name="flow">FileLockService 在调用方上下文压入的链节点（释放时一并失效）</param>
    internal BatchLock(IReadOnlyList<FileLock> locks, LeaseFlowNode? flow = null) {
        _locks = locks;
        _flow = flow;
        FilePaths = locks.Select(l => l.FilePath).ToList();
    }

    /// <summary>
    /// 释放所有锁（按相反顺序）
    /// </summary>
    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return ValueTask.CompletedTask;
        _flow?.Deactivate();

        return new ValueTask(Task.WhenAll(_locks.Select(l => l.DisposeAsync().AsTask())));
    }
}

/// <summary>
/// 批量锁获取结果
/// </summary>
public sealed class BatchLockResult {
    /// <summary>
    /// 是否成功获取所有锁
    /// </summary>
    public bool Success { get; }

    /// <summary>
    /// 批量锁对象（仅当 Success 为 true 时有效）
    /// </summary>
    public BatchLock? Lock { get; }

    /// <summary>
    /// 错误信息（仅当 Success 为 false 时有效）
    /// </summary>
    public string? ErrorMessage { get; }

    /// <summary>
    /// 获取锁所用时间
    /// </summary>
    public TimeSpan? AcquisitionTime { get; }

    private BatchLockResult(bool success, BatchLock? batchLock, string? errorMessage, TimeSpan? acquisitionTime) {
        Success = success;
        Lock = batchLock;
        ErrorMessage = errorMessage;
        AcquisitionTime = acquisitionTime;
    }

    /// <summary>构造成功结果</summary>
    internal static BatchLockResult SuccessResult(BatchLock batchLock, TimeSpan acquisitionTime) {
        return new BatchLockResult(true, batchLock, null, acquisitionTime);
    }

    /// <summary>构造错误结果</summary>
    internal static BatchLockResult ErrorResult(string errorMessage) {
        return new BatchLockResult(false, null, errorMessage, null);
    }

    /// <summary>构造超时结果，记录超时文件路径与已耗时</summary>
    internal static BatchLockResult TimeoutResult(string filePath, TimeSpan elapsed) {
        return new BatchLockResult(false, null, $"Timeout acquiring lock for '{filePath}' after {elapsed.TotalSeconds}s", elapsed);
    }

    /// <summary>
    /// 获取锁对象（仅当 Success 为 true 时调用）
    /// </summary>
    public BatchLock GetLock() {
        return Lock ?? throw new InvalidOperationException("Lock is not available when Success is false");
    }
}

/// <summary>
/// 文件锁服务，提供批量获取文件锁的功能
/// </summary>
public static class FileLockService {
    /// <summary>
    /// 批量获取文件锁
    /// </summary>
    /// <param name="filePaths">要锁定的文件路径列表</param>
    /// <param name="timeout">超时时间</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="clock">时钟服务</param>
    /// <returns>批量锁获取结果</returns>
    /// <remarks>
    /// 此方法会自动对文件路径进行排序，确保按统一顺序获取锁，防止死锁。
    /// 建议始终使用此方法而不是单独获取多个文件的锁。
    /// </remarks>
    public static Task<BatchLockResult> AcquireBatchAsync(
        IReadOnlyList<string> filePaths,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        IClockService? clock = null) {
        // 在调用方 ExecutionContext 上同步压栈，使「外层持锁 → 内层再取锁」的同链调用可被识别。
        var flow = LeaseFlowContext.Enter();
        return AcquireBatchCoreAsync(filePaths, timeout, null, cancellationToken, clock, flow);
    }

    /// <summary>
    /// 批量获取文件锁 — 租约文件与业务文件落在同一文件系统。
    /// </summary>
    /// <param name="filePaths">要锁定的文件路径列表</param>
    /// <param name="timeout">超时时间</param>
    /// <param name="fs">业务文件所在的文件系统；租约文件写到同一处，
    /// 否则注入的内存/虚拟文件系统会与默认物理文件系统分叉，见 TASK159 §5.3</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="clock">时钟服务</param>
    /// <returns>批量锁获取结果</returns>
    public static Task<BatchLockResult> AcquireBatchAsync(
        IReadOnlyList<string> filePaths,
        TimeSpan timeout,
        IFileSystem? fs,
        CancellationToken cancellationToken = default,
        IClockService? clock = null) {
        var flow = LeaseFlowContext.Enter();
        return AcquireBatchCoreAsync(filePaths, timeout, fs, cancellationToken, clock, flow);
    }

    private static async Task<BatchLockResult> AcquireBatchCoreAsync(
        IReadOnlyList<string> filePaths,
        TimeSpan timeout,
        IFileSystem? fs,
        CancellationToken cancellationToken,
        IClockService? clock,
        LeaseFlowNode flow) {
        var c = clock ?? SystemClockService.Instance;
        if (filePaths.Count == 0) {
            flow.Deactivate();
            return BatchLockResult.ErrorResult("No files specified");
        }

        // 去重并排序（防止死锁的关键）
        var sorted = filePaths
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var acquired = new List<FileLock>();
        var startTime = c.GetUtcNow();

        try {
            foreach (var filePath in sorted) {
                var remaining = timeout - (c.GetUtcNow() - startTime);
                if (remaining <= TimeSpan.Zero) {
                    flow.Deactivate();
                    return BatchLockResult.TimeoutResult(filePath, c.GetUtcNow() - startTime);
                }

                try {
                    var fileLock = await FileLock.AcquireAsync(filePath, remaining, cancellationToken, fs: fs)
                        .ConfigureAwait(false);
                    acquired.Add(fileLock);
                } catch (TimeoutException) {
                    flow.Deactivate();
                    return BatchLockResult.TimeoutResult(filePath, c.GetUtcNow() - startTime);
                } catch (OperationCanceledException) {
                    flow.Deactivate();
                    await ReleaseAllReverse(acquired).ConfigureAwait(false);
                    throw;
                }
            }

            var batchLock = new BatchLock(acquired, flow);
            return BatchLockResult.SuccessResult(batchLock, c.GetUtcNow() - startTime);
        } catch (OperationCanceledException) {
            flow.Deactivate();
            await ReleaseAllReverse(acquired).ConfigureAwait(false);
            throw;
        } catch (Exception ex) {
            flow.Deactivate();
            await ReleaseAllReverse(acquired).ConfigureAwait(false);
            return BatchLockResult.ErrorResult($"Failed to acquire batch lock: {ex.Message}");
        }
    }

    /// <summary>
    /// 获取单个文件的锁（内部使用批量锁）
    /// </summary>
    /// <param name="filePath">文件路径</param>
    /// <param name="timeout">超时时间</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="clock">时钟服务</param>
    /// <returns>批量锁获取结果</returns>
    public static Task<BatchLockResult> AcquireAsync(
        string filePath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        IClockService? clock = null) {
        return AcquireBatchAsync([filePath], timeout, cancellationToken, clock);
    }

    /// <summary>
    /// 获取单个文件的锁 — 租约文件与业务文件落在同一文件系统。
    /// </summary>
    /// <param name="filePath">文件路径</param>
    /// <param name="timeout">超时时间</param>
    /// <param name="fs">业务文件所在的文件系统</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="clock">时钟服务</param>
    /// <returns>批量锁获取结果（单元素）</returns>
    public static Task<BatchLockResult> AcquireAsync(
        string filePath,
        TimeSpan timeout,
        IFileSystem? fs,
        CancellationToken cancellationToken = default,
        IClockService? clock = null) {
        return AcquireBatchAsync([filePath], timeout, fs, cancellationToken, clock);
    }

    private static async ValueTask ReleaseAllReverse(List<FileLock> acquired, ILogger? logger = null) {
        for (var i = acquired.Count - 1; i >= 0; i--) {
            try { await acquired[i].Release().ConfigureAwait(false); } catch (Exception ex) { logger?.LogWarning(ex, "BatchLock: failed to release lock during rollback"); }
        }
    }
}