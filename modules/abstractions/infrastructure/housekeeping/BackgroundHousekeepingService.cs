namespace Infrastructure.Housekeeping;

/// <summary>
/// 后台家政清理调度服务 — 对齐 TS startBackgroundHousekeeping
/// 启动后延迟 10 分钟执行首次清理，之后每 24 小时循环执行
/// 使用标记文件节流，24 小时内不重复执行
/// </summary>
public sealed class BackgroundHousekeepingService : PeriodicBackgroundServiceBase {
    private readonly IHousekeepingService _housekeeping;
    private readonly IFileSystem _fs;
    private readonly IClockService _clock;
    private readonly ILogger<BackgroundHousekeepingService>? _logger;

    /// <inheritdoc/>
    protected override TimeSpan InitialDelay => FeatureFlagCatalog.GetTimeSpan("BackgroundHousekeepingService.DurationMs");
    /// <inheritdoc/>
    protected override TimeSpan Interval => FeatureFlagCatalog.GetTimeSpan("BackgroundHousekeepingService.Duration1Ms");
    /// <inheritdoc/>
    protected override IClockService Clock => _clock;
    /// <inheritdoc/>
    protected override ILogger? Logger => _logger;
    /// <inheritdoc/>
    protected override string ServiceName => "后台家政清理服务";

    private static readonly string JccDir = AppDataConstants.Paths.JccDirectory;
    private static readonly string MarkerFilePath = Path.Combine(
        AppDataConstants.Paths.JccDirectory, ".housekeeping-last-run");

    private static readonly TimeSpan MarkerValidity = FeatureFlagCatalog.GetTimeSpan("BackgroundHousekeepingService.MarkerValidityMs");

    /// <summary>
    /// 构造函数 — 注入家政清理服务、文件系统、时钟和日志
    /// </summary>
    /// <param name="housekeeping">家政清理服务</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="clock">时钟服务</param>
    /// <param name="logger">日志记录器，可为 null</param>
    public BackgroundHousekeepingService(
        IHousekeepingService housekeeping,
        IFileSystem fs,
        IClockService clock,
        ILogger<BackgroundHousekeepingService>? logger = null) {
        _housekeeping = housekeeping;
        _fs = fs;
        _clock = clock;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken cancellationToken) {
        if (IsRecentlyRun()) return;

        try {
            var count = await _housekeeping.RunAllCleanupAsync(currentSessionId: null, cancellationToken).ConfigureAwait(false);
            await WriteMarkerFileAsync().ConfigureAwait(false);

            if (count > 0) {
                _logger?.LogDebug("后台家政清理执行完成，清理 {Count} 项", count);
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogDebug(ex, "后台家政清理执行失败");
        }
    }

    private bool IsRecentlyRun() {
        try {
            if (!_fs.FileExists(MarkerFilePath)) return false;

            var lastRun = _fs.GetLastWriteTimeUtc(MarkerFilePath);
            return _clock.GetUtcNow() - lastRun < MarkerValidity;
        } catch {
            return false;
        }
    }

    private async Task WriteMarkerFileAsync() {
        try {
            if (!_fs.DirectoryExists(JccDir)) {
                _fs.CreateDirectory(JccDir);
            }

            await _fs.WriteAllText(MarkerFilePath, _clock.GetUtcNow().ToString("O")).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "写入家政清理标记文件失败");
        }
    }
}