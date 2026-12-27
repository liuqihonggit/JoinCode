namespace IO.Services;

/// <summary>
/// 升级服务 — 版本检查 + 下载更新 + 应用更新（原子替换）
/// 未显式注入 IUpdateSource 时，按 settings.yml 的 update 节点（环境变量覆盖）懒加载更新源（ADR 0226）
/// > ADR: 0064
/// </summary>
public sealed partial class UpgradeService : ServiceEntity, IUpgradeService {
    private readonly HttpClient _httpClient;
    private readonly string _repoOwner;
    private readonly string _repoName;
    private readonly IUpdateSource? _updateSource;
    private readonly UpdateSourceConfig? _updateSourceConfig;
    private readonly IFileSystem _fs;
    private readonly IDownloader? _downloader;
    private readonly ILogger<UpgradeService>? _logger;
    private IUpdateSource? _resolvedUpdateSource;
    private UpdateSourceConfig? _resolvedConfig;
    private bool _updateSourceResolved;
    private Version? _cachedLatest;

    /// <summary>
    /// 构造升级服务实例
    /// </summary>
    /// <param name="httpClient">用于访问 GitHub API 的 HTTP 客户端</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="repoOwner">GitHub 仓库所有者，缺省回退到默认仓库</param>
    /// <param name="repoName">GitHub 仓库名称，缺省回退到默认仓库</param>
    /// <param name="updateSource">更新源（显式注入，测试/特殊场景用）</param>
    /// <param name="updateSourceConfig">更新源配置（显式注入；缺省按 settings.yml + 环境变量解析）</param>
    /// <param name="downloader">多线程分片下载器(可选,DI 注入;未注入时回退单线程流式)</param>
    /// <param name="logger">日志记录器</param>
    public UpgradeService(
        HttpClient httpClient,
        IFileSystem fs,
        string? repoOwner = null,
        string? repoName = null,
        IUpdateSource? updateSource = null,
        UpdateSourceConfig? updateSourceConfig = null,
        IDownloader? downloader = null,
        ILogger<UpgradeService>? logger = null) {
        _httpClient = httpClient;
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _repoOwner = repoOwner ?? JccEndpointsResolver.RepoOwner;
        _repoName = repoName ?? JccEndpointsResolver.RepoName;
        _updateSource = updateSource;
        _updateSourceConfig = updateSourceConfig;
        _downloader = downloader;
        _logger = logger;
    }

    /// <summary>
    /// 解析更新源 — 显式注入优先；否则按 settings.yml 的 update 节点（环境变量覆盖）懒创建并缓存
    /// </summary>
    private async Task<IUpdateSource?> GetUpdateSourceAsync(CancellationToken ct) {
        if (_updateSource is not null) return _updateSource;
        if (_updateSourceResolved) return _resolvedUpdateSource;

        IUpdateSource? created = null;
        try {
            var config = _updateSourceConfig
                ?? await UpdateSourceConfigResolver.ResolveAsync(_fs, ct).ConfigureAwait(false);
            _resolvedConfig = config;
            created = UpdateSourceFactory.Create(config, _httpClient, _fs, _logger);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "UpgradeService: 创建更新源失败，视为未配置更新源");
        }
        _resolvedUpdateSource = created;
        _updateSourceResolved = true;
        return created;
    }

    /// <summary>
    /// 获取当前应用程序版本号
    /// </summary>
    /// <returns>当前程序集版本，无法解析时回退到 0.1.0</returns>
    public Version GetCurrentVersion() {
        return typeof(UpgradeService).Assembly.GetName().Version ?? new Version(0, 1, 0);
    }

    /// <summary>
    /// 异步获取最新版本号 — 优先走 IUpdateSource，回退到 GitHub Releases API
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>最新版本号；获取失败或无法解析时返回 null</returns>
    public async Task<Version?> GetLatestVersionAsync(CancellationToken ct = default) {
        if (_cachedLatest != null) return _cachedLatest;

        var updateSource = await GetUpdateSourceAsync(ct).ConfigureAwait(false);
        if (updateSource is not null) {
            var manifest = await updateSource.GetManifestAsync(ct).ConfigureAwait(false);
            if (manifest is not null && Version.TryParse(manifest.LatestVersion, out var version)) {
                _cachedLatest = version;
                return version;
            }
        }

        try {
            var url = $"{JccEndpointsResolver.GitHubApiBase}/repos/{_repoOwner}/{_repoName}/releases/latest";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("User-Agent", BrandConstants.ProductName);

            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var tagName = doc.RootElement.GetProperty("tag_name").GetString();

            if (tagName != null && tagName.StartsWith('v'))
                tagName = tagName[1..];

            if (Version.TryParse(tagName, out var version)) {
                _cachedLatest = version;
                return version;
            }
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "UpgradeService: 获取最新版本失败");
        }

        return null;
    }

    /// <summary>
    /// 判断是否有可用更新 — 最新版本号大于当前版本号时返回 true
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>有更新返回 true；否则返回 false</returns>
    public async Task<bool> IsUpdateAvailableAsync(CancellationToken ct = default) {
        var latest = await GetLatestVersionAsync(ct).ConfigureAwait(false);
        return latest != null && latest > GetCurrentVersion();
    }

    /// <inheritdoc/>
    public async Task<UpdateManifestEntry?> GetUpdateEntryAsync(CancellationToken ct = default) {
        var updateSource = await GetUpdateSourceAsync(ct).ConfigureAwait(false);
        if (updateSource is null) {
            _logger?.LogDebug("UpgradeService: 无可用更新源，无法获取更新条目");
            return null;
        }

        try {
            var manifest = await updateSource.GetManifestAsync(ct).ConfigureAwait(false);
            if (manifest is null || manifest.Releases.Count == 0)
                return null;

            var currentVersion = GetCurrentVersion();
            foreach (var entry in manifest.Releases) {
                if (!Version.TryParse(entry.Version, out var entryVersion))
                    continue;

                if (entryVersion > currentVersion)
                    return entry;
            }

            return null;
        } catch (Exception ex) {
            _logger?.LogError(ex, "UpgradeService: 获取更新条目失败");
            return null;
        }
    }

    /// <inheritdoc/>

    public async Task<UpdateResult> DownloadUpdateAsync(
        UpdateManifestEntry entry,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default) {
        var updateSource = await GetUpdateSourceAsync(ct).ConfigureAwait(false);
        if (updateSource is null)
            return UpdateResult.Failed("未注入 IUpdateSource，无法下载更新");

        try {
            var tempDir = GetUpdateTempDirectory();
            _fs.CreateDirectory(tempDir);
            var downloadedPath = _fs.CombinePath(tempDir, $"{BrandConstants.CliCommandName}.exe.new");

            var downloadUrl = await updateSource.GetDownloadUrlAsync(entry, ct).ConfigureAwait(false);
            long totalRead;

            if (_downloader is not null && !string.IsNullOrEmpty(downloadUrl))
                totalRead = await DownloadWithDownloaderAsync(downloadUrl, downloadedPath, entry, progress, ct).ConfigureAwait(false);
            else
                totalRead = await DownloadFromStreamAsync(updateSource, entry, downloadedPath, progress, ct).ConfigureAwait(false);

            var actualHash = await ComputeSha256Async(downloadedPath, ct).ConfigureAwait(false);
            if (!string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase)) {
                _fs.DeleteFile(downloadedPath);
                return UpdateResult.Failed($"SHA256 校验失败: 期望={entry.Sha256}, 实际={actualHash}");
            }

            _logger?.LogInformation("UpgradeService: 下载完成 {Path} ({Bytes} bytes, SHA256={Hash})", downloadedPath, totalRead, actualHash);
            return UpdateResult.Succeeded(downloadedPath: downloadedPath, requiresRestart: false);
        } catch (Exception ex) {
            _logger?.LogError(ex, "UpgradeService: 下载更新失败");
            return UpdateResult.Failed(ex.Message);
        }
    }

    /// <summary>
    /// 多线程分片下载(IDownloader) — 远程源走此路径,复用基建
    /// </summary>

    private async Task<long> DownloadWithDownloaderAsync(
        string url, string downloadedPath, UpdateManifestEntry entry,
        IProgress<UpdateDownloadProgress>? progress, CancellationToken ct) {
        var downloader = _downloader ?? throw new InvalidOperationException("更新下载器未配置");
        var dlProgress = AdaptProgress(progress, entry.SizeBytes);
        // MaxThreads 省略 = 自动(按文件大小自适应分片);不支持 Range 的源由 DownloadSession 自动降级单流
        var options = new DownloadOptions { Resume = true };
        await using var session = downloader.StartDownload(url, downloadedPath, options, dlProgress, ct);
        var result = await session.WaitForCompletionAsync(ct).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException($"下载失败: {result.ErrorMessage}");
        return result.DownloadedBytes;
    }

    /// <summary>
    /// 单线程流式回退 — 本地文件源(LocalFile)或未注入 IDownloader 时走此路径
    /// </summary>

    private async Task<long> DownloadFromStreamAsync(
        IUpdateSource updateSource, UpdateManifestEntry entry, string downloadedPath,
        IProgress<UpdateDownloadProgress>? progress, CancellationToken ct) {
        long totalRead = 0;
        await using var sourceStream = await updateSource.DownloadAsync(entry, progress, ct).ConfigureAwait(false);
        await using var fileStream = _fs.Open(downloadedPath, FileMode.Create);

        var buffer = new byte[81920];
        int read;
        while ((read = await sourceStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0) {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            totalRead += read;
            if (progress is not null && entry.SizeBytes > 0) {
                progress.Report(new UpdateDownloadProgress {
                    BytesDownloaded = totalRead,
                    TotalBytes = entry.SizeBytes,
                    BytesPerSecond = 0
                });
            }
        }
        return totalRead;
    }

    private static IProgress<DownloadProgress>? AdaptProgress(IProgress<UpdateDownloadProgress>? progress, long totalBytes) {
        if (progress is null) return null;
        return new Progress<DownloadProgress>(p => progress.Report(new UpdateDownloadProgress {
            BytesDownloaded = p.DownloadedBytes,
            TotalBytes = p.TotalBytes > 0 ? p.TotalBytes : totalBytes,
            BytesPerSecond = (long)p.SpeedBps,
        }));
    }

    /// <inheritdoc/>
    public Task<UpdateResult> ApplyUpdateAsync(string downloadedExePath, CancellationToken ct = default) {
        try {
            if (!_fs.FileExists(downloadedExePath))
                return Task.FromResult(UpdateResult.Failed($"下载的文件不存在: {downloadedExePath}"));

            var currentExePath = Environment.ProcessPath
                ?? Process.GetCurrentProcess().MainModule?.FileName
                ?? throw new InvalidOperationException("无法确定当前 exe 路径");

            // 单文件替换只对历史 CLI 宿主 jcc.exe 成立；jcc-gui.exe 等其它宿主必须走整包更新器，
            // 否则会把下载来的 jcc.exe 覆盖到 jcc-gui.exe 上（ADR 0254）。
            var singleExeName = $"{BrandConstants.CliCommandName}.exe";
            var currentExeName = Path.GetFileName(currentExePath);
            if (!string.Equals(currentExeName, singleExeName, StringComparison.OrdinalIgnoreCase)) {
                return Task.FromResult(UpdateResult.Failed(
                    $"单文件替换仅支持 {singleExeName}（当前宿主: {currentExeName}）；请使用 /upgrade apply 走整包更新器"));
            }

            var backupPath = currentExePath + ".old";

            if (_fs.FileExists(backupPath))
                _fs.DeleteFile(backupPath);

            _logger?.LogInformation("UpgradeService: 备份当前 exe {Current} → {Backup}", currentExePath, backupPath);
            _fs.MoveFile(currentExePath, backupPath);

            try {
                _logger?.LogInformation("UpgradeService: 替换 exe {Downloaded} → {Current}", downloadedExePath, currentExePath);
                _fs.MoveFile(downloadedExePath, currentExePath);
            } catch (Exception ex) {
                _logger?.LogError(ex, "UpgradeService: 替换失败，回滚备份 {Backup} → {Current}", backupPath, currentExePath);
                _fs.MoveFile(backupPath, currentExePath);
                return Task.FromResult(UpdateResult.Failed($"替换失败已回滚: {ex.Message}"));
            }

            try { _fs.DeleteFile(backupPath); } catch (Exception ex) { _logger?.LogWarning(ex, "UpgradeService: 清理备份文件失败 {Backup}", backupPath); }

            _logger?.LogInformation("UpgradeService: 更新应用成功，需重启生效");
            return Task.FromResult(UpdateResult.Succeeded(downloadedPath: currentExePath, backupPath: backupPath, requiresRestart: true));
        } catch (Exception ex) {
            _logger?.LogError(ex, "UpgradeService: 应用更新失败");
            return Task.FromResult(UpdateResult.Failed(ex.Message));
        }
    }

    /// <inheritdoc/>
    public async Task<UpdateResult> DownloadBundleAsync(
        UpdateManifestEntry entry,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.BundleUrl) || string.IsNullOrWhiteSpace(entry.BundleSha256))
            return UpdateResult.Failed("清单未提供整包更新信息（bundleUrl / bundleSha256）");

        try {
            // 先解析更新源配置（manifestUrl 用于解析相对 bundleUrl）
            _ = await GetUpdateSourceAsync(ct).ConfigureAwait(false);
            var tempDir = GetUpdateTempDirectory();
            _fs.CreateDirectory(tempDir);
            var fileName = Path.GetFileName(entry.BundleUrl.Split('?')[0]);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = $"JoinCode-{entry.Version}-win-x64.zip";
            var downloadedPath = _fs.CombinePath(tempDir, fileName);
            var url = ResolveBundleUrl(entry.BundleUrl);

            long totalRead;
            if (_downloader is not null) {
                var bundleEntry = new UpdateManifestEntry {
                    Version = entry.Version,
                    DownloadUrl = entry.BundleUrl,
                    Sha256 = entry.BundleSha256,
                    SizeBytes = entry.BundleSizeBytes,
                };
                totalRead = await DownloadWithDownloaderAsync(url, downloadedPath, bundleEntry, progress, ct).ConfigureAwait(false);
            } else {
                totalRead = await DownloadUrlToFileAsync(url, downloadedPath, entry, progress, ct).ConfigureAwait(false);
            }

            var actualHash = await ComputeSha256Async(downloadedPath, ct).ConfigureAwait(false);
            if (!string.Equals(actualHash, entry.BundleSha256, StringComparison.OrdinalIgnoreCase)) {
                _fs.DeleteFile(downloadedPath);
                return UpdateResult.Failed($"整包 SHA256 校验失败: 期望={entry.BundleSha256}, 实际={actualHash}");
            }
            _logger?.LogInformation("UpgradeService: 整包下载完成 {Path} ({Bytes} bytes, SHA256={Hash})", downloadedPath, totalRead, actualHash);
            return UpdateResult.Succeeded(downloadedPath: downloadedPath, requiresRestart: false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogError(ex, "UpgradeService: 下载整包失败");
            return UpdateResult.Failed(ex.Message);
        }
    }

    /// <inheritdoc/>
    public Task<UpdateResult> StartUpdaterAsync(string bundleZipPath, UpdateManifestEntry entry, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(entry);
        try {
            var processPath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            var exeDir = string.IsNullOrEmpty(processPath) ? null : Path.GetDirectoryName(processPath);
            if (string.IsNullOrEmpty(exeDir) || string.IsNullOrEmpty(processPath))
                return Task.FromResult(UpdateResult.Failed("无法确定当前宿主 exe 目录"));
            var restartExeName = Path.GetFileName(processPath);
            var launch = SelfUpdateLauncher.Launch(_fs, exeDir, Environment.ProcessId, restartExeName, bundleZipPath, entry.BundleSha256 ?? "");
            if (!launch.Success) return Task.FromResult(UpdateResult.Failed(launch.ErrorMessage ?? "启动更新器失败"));
            _logger?.LogInformation("UpgradeService: 更新器已启动 zip={Zip} restart={Restart}", bundleZipPath, restartExeName);
            return Task.FromResult(UpdateResult.Succeeded(downloadedPath: bundleZipPath, requiresRestart: true));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            _logger?.LogError(ex, "UpgradeService: 启动更新器失败");
            return Task.FromResult(UpdateResult.Failed(ex.Message));
        }
    }

    private string ResolveBundleUrl(string bundleUrl) {
        if (Uri.TryCreate(bundleUrl, UriKind.Absolute, out var absolute)) return absolute.ToString();
        var manifestUrl = (_resolvedConfig ?? _updateSourceConfig)?.GetManifestUrl() ?? JccEndpointsResolver.UpdateManifestUrl;
        return new Uri(new Uri(manifestUrl), bundleUrl).ToString();
    }

    private async Task<long> DownloadUrlToFileAsync(string url, string downloadedPath, UpdateManifestEntry entry, IProgress<UpdateDownloadProgress>? progress, CancellationToken ct) {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("User-Agent", BrandConstants.ProductName);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = _fs.Open(downloadedPath, FileMode.Create);
        var buffer = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0) {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            totalRead += read;
            if (progress is not null && entry.BundleSizeBytes > 0) {
                progress.Report(new UpdateDownloadProgress {
                    BytesDownloaded = totalRead,
                    TotalBytes = entry.BundleSizeBytes,
                    BytesPerSecond = 0,
                });
            }
        }
        return totalRead;
    }

    /// <summary>
    /// 获取更新临时目录 — exe 同目录下的 .update 子目录（确保同卷，File.Move 同卷才原子）
    /// </summary>
    private static string GetUpdateTempDirectory() {
        var exePath = Environment.ProcessPath
            ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? AppContext.BaseDirectory;
        var exeDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        return Path.Combine(exeDir, ".update");
    }

    /// <summary>
    /// 计算文件 SHA256（小写十六进制）
    /// </summary>
    private async Task<string> ComputeSha256Async(string filePath, CancellationToken ct) {
        using var sha256 = SHA256.Create();
        await using var stream = _fs.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}