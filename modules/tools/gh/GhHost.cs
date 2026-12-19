namespace JoinCode.Gh;

/// <summary>
/// gh 工具的进程级宿主 — 在 DI 容器之外手工装配依赖(gh 是独立 exe,启动即用)
/// <para>关键: 必须把同一个 IDownloader 同时交给 GitHubApiClient 和 GitHubToolHandlers,
/// 否则 GitHubApiClient._downloader 为 null,日志/artifact 会退化成单流顺序下载</para>
/// </summary>
internal static class GhHost {
    private static GitHubToolHandlers? s_handler;
    private static JoinCode.Persistence.KvStore.PithosKvStore? s_kvStore;
    private static bool s_exitHookRegistered;

    /// <summary>
    /// 关闭进程级资源 — 尤其是 LSM 缓存。
    /// <para>PithosDb 的写在进程退出时若没走 Dispose 就不会落盘(实测 18 天 WAL 文件一个字节没长),
    /// 于是 gh 的 API/日志缓存永远命中不了: 每次 run view 都重下整份日志(18–30s)。</para>
    /// </summary>
    internal static void Shutdown() {
        var store = Interlocked.Exchange(ref s_kvStore, null);
        s_handler = null;
        if (store is null) return;
        try {
            store.DisposeAsync().AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 进程退出前的同步收尾,无异步上下文可用
        } catch {
            // 关闭失败不影响本次已输出的结果
        }
    }

    internal static GitHubToolHandlers BuildHandler() {
        if (s_handler is not null) return s_handler;
        var fs = IO.FileSystem.FileSystemFactory.Create();
        var httpClient = new HttpClient();

        // 真实分片下载器(Range+PLINQ/真异步并发) — 日志 302 到 Azure blob,支持 Accept-Ranges
        // 被 JCC_GH_NO_RANGE=1 关闭时回退单流,便于对比排查
        var useRange = !string.Equals(Environment.GetEnvironmentVariable(JccEnvVar.GhNoRange.ToValue()), "1", StringComparison.Ordinal);
        IDownloader downloader = useRange
            ? new Infrastructure.Network.Downloader.Coordinator.RangeDownloader(HttpClientProviderFactory.Create(), fs)
            : new SimpleDownloader(httpClient);

        var apiClient = new IO.ProcessService.GitHubApiClient(
            httpClient,
            fs,
            logger: GhDebugLogger.IsEnabled ? new GhDebugLogger<IO.ProcessService.GitHubApiClient>() : null,
            downloader: downloader);
        var processService = IO.ProcessService.ProcessServiceFactory.Create();
        var git = new IO.ProcessService.GitCommandRunner(processService);
        var kvDir = System.IO.Path.Combine(JoinCode.Abstractions.Configuration.AppData.AppDataConstants.Paths.GhCacheDirectory, "kvstore");
        try {
            System.IO.Directory.CreateDirectory(kvDir);
            s_kvStore = new JoinCode.Persistence.KvStore.PithosKvStore(kvDir);
        } catch (Exception ex) {
            // 缓存不可用（用户目录只读/沙箱写保护/磁盘满等）时降级为无缓存运行：
            // gh 主功能不依赖缓存，不能因缓存初始化失败让 GhDispatcher 静态构造整体崩溃。
            s_kvStore = null;
            if (GhDebugLogger.IsEnabled)
                Console.Error.WriteLine(
                    "[gh] 缓存目录不可用，已降级为无缓存运行: "
                    + $"{kvDir} | {ex.GetType().Name}: {ex.Message}");
        }
        if (!s_exitHookRegistered) {
            s_exitHookRegistered = true;
            // 兜底: 异常路径可能没走到 GhSubCommand 的 finally,ProcessExit 再补一次
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
        }
        // 缓存异常此前被 catch 静默吞掉(logger=null),表现成「缓存永远 miss、每次重下日志」却无人知晓。
        // JCC_GH_DEBUG=1 时把 gh 内部日志打到 stderr,便于定位。
        ILogger<GitHubToolHandlers>? logger = GhDebugLogger.IsEnabled ? new GhDebugLogger<GitHubToolHandlers>() : null;
        s_handler = new GitHubToolHandlers(downloader, fs, apiClient, git, logger, s_kvStore);
        return s_handler;
    }
}

/// <summary>JCC_GH_DEBUG=1 时把 gh 的 ILogger 输出到 stderr — stdout 只留数据</summary>
internal sealed class GhDebugLogger<T> : ILogger<T> {
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) {
        if (!IsEnabled(logLevel)) return;
        Console.Error.WriteLine($"[gh] {formatter(state, exception)}");
        if (exception is not null) Console.Error.WriteLine($"    {exception.GetType().Name}: {exception.Message}");
    }
}

internal static class GhDebugLogger {
    internal static bool IsEnabled => string.Equals(Environment.GetEnvironmentVariable(JccEnvVar.GhDebug.ToValue()), "1", StringComparison.Ordinal);
}

/// <summary>单流顺序下载器 — 仅作 JCC_GH_NO_RANGE=1 时的对照/兜底路径</summary>
internal sealed class SimpleDownloader(HttpClient http) : IDownloader {
    public IDownloadSession StartDownload(
        string url, string filePath, DownloadOptions? options = null,
        IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).GetAwaiter().GetResult();  // style-allow: sync-block — 同步工具适配层: gh 同步入口复用异步 HttpClient
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? 0;
        using var src = resp.Content.ReadAsStream(cancellationToken);
        using var dst = File.Create(filePath);
        src.CopyTo(dst);
        sw.Stop();
        var info = new FileInfo(filePath);
        return new SimpleDownloadSession(new DownloadResult(
            Success: true, FilePath: filePath, TotalBytes: total,
            DownloadedBytes: info.Length, Elapsed: sw.Elapsed,
            FinalState: DownloadState.Completed));
    }
}

internal sealed class SimpleDownloadSession(DownloadResult result) : IDownloadSession {
    public DownloadState State => result.FinalState;
    public Task PauseAsync(CancellationToken ct = default) => throw new NotSupportedException("SimpleDownloader 不支持暂停");
    public Task ResumeAsync(CancellationToken ct = default) => throw new NotSupportedException("SimpleDownloader 不支持恢复");
    public Task CancelAsync(CancellationToken ct = default) => throw new NotSupportedException("SimpleDownloader 不支持取消");
    public Task<DownloadResult> WaitForCompletionAsync(CancellationToken ct = default) => Task.FromResult(result);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
