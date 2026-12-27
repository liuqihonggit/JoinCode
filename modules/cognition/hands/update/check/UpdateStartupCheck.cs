namespace IO.Services.Update;

/// <summary>
/// 启动更新检查结果 — 后台检查完成后由宿主展示（TUI SystemNotice / 非交互 stderr）
/// </summary>
public sealed record UpdateCheckOutcome {
    /// <summary>是否实际发起了检查（总开关/用户开关/未到间隔跳过时为 false）</summary>
    public bool Checked { get; init; }

    /// <summary>是否发现高于当前版本的版本</summary>
    public bool UpdateAvailable { get; init; }

    /// <summary>清单最新版本号（发现更新时非 null）</summary>
    public string? LatestVersion { get; init; }

    /// <summary>是否已自动下载并替换 exe（下次启动生效）</summary>
    public bool AutoUpdated { get; init; }

    /// <summary>面向用户的提示文案；null 表示无提示（未发现更新或被门控跳过）</summary>
    public string? Message { get; init; }

    /// <summary>构造跳过/失败占位结果</summary>
    /// <param name="message">可选提示文案（默认 null = 静默）</param>
    public static UpdateCheckOutcome Skipped(string? message = null) =>
        new() { Checked = false, Message = message };
}

/// <summary>
/// 启动更新检查状态 — 持久化在 ~/.jcc/update-check.json（ADR 0226）
/// </summary>
public sealed record UpdateCheckState {
    /// <summary>最近一次完成检查的 UTC 时间</summary>
    public DateTimeOffset? LastCheckedAt { get; init; }
}

/// <summary>
/// 启动时后台更新检查 — 间隔由 settings.yml 的 update 节点控制（默认 24h；0=每次打开），
/// 总开关 JCC_UPDATE_CHECK；autoUpdate=true 时后台下载并替换 exe，否则只给提示（ADR 0226）
/// </summary>
public static class UpdateStartupCheck {
    /// <summary>状态文件名（位于 ~/.jcc/ 下）</summary>
    public const string StateFileName = "update-check.json";

    private static Task<UpdateCheckOutcome>? s_backgroundTask;

    /// <summary>当前进程已启动的后台检查任务（未启动为 null）— TUI 在引擎加载后读取提示</summary>
    public static Task<UpdateCheckOutcome>? CurrentBackgroundTask => s_backgroundTask;

    /// <summary>
    /// 清理上次自动更新残留的 exe.old 备份（运行中无法删除旧映像，下次启动补删；best-effort）
    /// </summary>
    /// <param name="fs">文件系统</param>
    public static void TryCleanupStaleBackup(IFileSystem fs) {
        ArgumentNullException.ThrowIfNull(fs);
        try {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return;
            var backupPath = exePath + ".old";
            if (fs.FileExists(backupPath)) fs.DeleteFile(backupPath);
        } catch (Exception ex) {
            Diag.WriteLine($"[UPDATE] 清理旧版本备份失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 启动后台更新检查（进程内一次，不阻塞调用方）— 共享 HTTP 客户端 + 默认状态文件
    /// </summary>
    /// <param name="fs">文件系统</param>
    /// <returns>后台任务（读取结果用于提示）</returns>
    public static Task<UpdateCheckOutcome> StartBackground(IFileSystem fs) {
        ArgumentNullException.ThrowIfNull(fs);
        if (s_backgroundTask is not null) return s_backgroundTask;

        s_backgroundTask = Task.Run(async () => {
            try {
                var provider = HttpClientProviderFactory.Create();
                await using var upgrade = new UpgradeService(provider.GetClient().Client, fs);
                return await RunAsync(fs, upgrade).ConfigureAwait(false);
            } catch (Exception ex) {
                Diag.WriteLine($"[UPDATE] 启动更新检查失败: {ex.Message}");
                return UpdateCheckOutcome.Skipped();
            }
        });
        return s_backgroundTask;
    }

    /// <summary>
    /// 执行一次更新检查（含功能开关/用户开关/间隔门控）
    /// </summary>
    /// <param name="fs">文件系统</param>
    /// <param name="upgrade">升级服务</param>
    /// <param name="now">当前时间覆盖（测试用；null = 系统 UTC 时间）</param>
    /// <param name="stateFilePath">状态文件路径覆盖（测试用；null = ~/.jcc/update-check.json）</param>
    /// <param name="pendingStateFilePath">待安装标记路径覆盖（测试用；null = &lt;exeDir&gt;/.update/pending-update.json）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>检查结果（含面向用户的提示文案）</returns>
    public static async Task<UpdateCheckOutcome> RunAsync(
        IFileSystem fs,
        IUpgradeService upgrade,
        DateTimeOffset? now = null,
        string? stateFilePath = null,
        string? pendingStateFilePath = null,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(upgrade);
        if (!JccFeatureFlags.UpdateCheckEnabled) return UpdateCheckOutcome.Skipped();

        var config = await UpdateSourceConfigResolver.ResolveAsync(fs, ct).ConfigureAwait(false);
        if (!config.CheckOnStartup) return UpdateCheckOutcome.Skipped();

        var path = stateFilePath ?? GetStatePath(fs);
        var state = await ReadStateAsync(fs, path, ct).ConfigureAwait(false);
        var timestamp = now ?? DateTimeOffset.UtcNow;
        if (!IsDue(state?.LastCheckedAt, timestamp, config.CheckIntervalHours)) return UpdateCheckOutcome.Skipped();

        var pendingPath = pendingStateFilePath ?? GetDefaultPendingPath(fs);
        var outcome = await CheckAndMaybeApplyAsync(fs, upgrade, config, pendingPath, ct).ConfigureAwait(false);
        await SaveStateAsync(fs, path, new UpdateCheckState { LastCheckedAt = timestamp }, ct).ConfigureAwait(false);
        return outcome;
    }

    private static string GetDefaultPendingPath(IFileSystem fs) {
        var processPath = Environment.ProcessPath;
        var exeDir = string.IsNullOrEmpty(processPath)
            ? AppContext.BaseDirectory
            : Path.GetDirectoryName(processPath) ?? AppContext.BaseDirectory;
        return PendingUpdateBootstrap.GetPendingPath(fs, exeDir);
    }

    /// <summary>
    /// 是否到期需要检查 — 无记录或间隔 ≤0 时为真；否则距上次检查 ≥ intervalHours 小时
    /// </summary>
    /// <param name="lastCheckedAt">上次检查完成时间（null = 从未检查）</param>
    /// <param name="now">当前时间</param>
    /// <param name="intervalHours">检查间隔小时数（≤0 = 每次打开都检查）</param>
    /// <returns>到期返回 true</returns>
    public static bool IsDue(DateTimeOffset? lastCheckedAt, DateTimeOffset now, int intervalHours) {
        if (intervalHours <= 0 || lastCheckedAt is null) return true;
        return now - lastCheckedAt.Value >= TimeSpan.FromHours(intervalHours);
    }

    /// <summary>获取默认状态文件路径（~/.jcc/update-check.json）</summary>
    /// <param name="fs">文件系统</param>
    /// <returns>状态文件完整路径</returns>
    public static string GetStatePath(IFileSystem fs) =>
        fs.CombinePath(AppDataConstants.Paths.JccDirectory, StateFileName);

    private static async Task<UpdateCheckOutcome> CheckAndMaybeApplyAsync(
        IFileSystem fs, IUpgradeService upgrade, UpdateSourceConfig config, string pendingPath, CancellationToken ct) {
        using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        checkCts.CancelAfter(FeatureFlagCatalog.GetTimeSpan("UpdateStartupCheck.CheckTimeoutMs"));

        UpdateManifestEntry? entry;
        try {
            entry = await upgrade.GetUpdateEntryAsync(checkCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            return UpdateCheckOutcome.Skipped();
        }
        if (entry is null) return new UpdateCheckOutcome { Checked = true };
        // 旧清单没有整包信息时不走自动更新：单文件替换只覆盖 jcc.exe，会把 GUI/原生库留在旧版（ADR 0254）
        var hasBundle = !string.IsNullOrWhiteSpace(entry.BundleUrl) && !string.IsNullOrWhiteSpace(entry.BundleSha256);
        if (!config.AutoUpdate || !hasBundle) {
            return new UpdateCheckOutcome {
                Checked = true, UpdateAvailable = true, LatestVersion = entry.Version,
                Message = $"发现新版本 {entry.Version} — 运行 /upgrade 更新",
            };
        }
        return await DownloadBundleForNextStartAsync(fs, upgrade, entry, pendingPath, ct).ConfigureAwait(false);
    }

    private static async Task<UpdateCheckOutcome> DownloadBundleForNextStartAsync(
        IFileSystem fs, IUpgradeService upgrade, UpdateManifestEntry entry, string pendingPath, CancellationToken ct) {
        using var downloadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        downloadCts.CancelAfter(FeatureFlagCatalog.GetTimeSpan("UpdateStartupCheck.DownloadTimeoutMs"));

        var downloaded = await upgrade.DownloadBundleAsync(entry, null, downloadCts.Token).ConfigureAwait(false);
        if (!downloaded.Success || downloaded.DownloadedPath is null) {
            return new UpdateCheckOutcome {
                Checked = true, UpdateAvailable = true, LatestVersion = entry.Version,
                Message = $"发现新版本 {entry.Version}，自动下载失败: {downloaded.ErrorMessage}",
            };
        }

        try {
            await PendingUpdateBootstrap.SaveAsync(fs, pendingPath, new PendingUpdateState {
                Version = entry.Version,
                ZipPath = downloaded.DownloadedPath,
                Sha256 = entry.BundleSha256 ?? "",
            }, ct).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return new UpdateCheckOutcome {
                Checked = true, UpdateAvailable = true, LatestVersion = entry.Version,
                Message = $"新版本 {entry.Version} 下载完成但写入待安装标记失败: {ex.Message}",
            };
        }

        return new UpdateCheckOutcome {
            Checked = true, UpdateAvailable = true, LatestVersion = entry.Version, AutoUpdated = true,
            Message = $"新版本 {entry.Version} 已下载，下次启动将自动完成更新（或运行 /upgrade apply 立即重启更新）",
        };
    }

    private static async Task<UpdateCheckState?> ReadStateAsync(IFileSystem fs, string path, CancellationToken ct) {
        if (!fs.FileExists(path)) return null;
        try {
            await using var stream = fs.CreateStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return await RelaxedJsonSerializer.DeserializeAsync(
                stream, UpdateCheckJsonContext.Default.UpdateCheckState, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            Diag.WriteLine($"[UPDATE] 读取检查状态失败: {ex.Message}");
            return null;
        }
    }

    private static async Task SaveStateAsync(IFileSystem fs, string path, UpdateCheckState state, CancellationToken ct) {
        try {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) fs.CreateDirectory(dir);
            var json = RelaxedJsonSerializer.Serialize(state, UpdateCheckJsonContext.Default);
            await fs.WriteAllTextAsync(path, json, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            Diag.WriteLine($"[UPDATE] 写入检查状态失败: {ex.Message}");
        }
    }
}

/// <summary>启动更新检查状态 JSON 序列化上下文（NativeAOT 源码生成）</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(UpdateCheckState))]
internal sealed partial class UpdateCheckJsonContext : JsonSerializerContext;
