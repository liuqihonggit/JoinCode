namespace JoinCode.CliCommands;

/// <summary>CLI 视角的感知独立进程端点与可用性。</summary>
internal sealed record PerceptionDaemonCliEndpoint(string? BaseUrl, bool Available, string Detail);

/// <summary>
/// CLI 感知独立进程拉起/探测 — 供 <c>jcc perception watch|daemon</c> 子命令在 daemon 未运行时自动拉起。
/// 与查询端共用 <see cref="PerceptionDaemonRoutes"/> 端口/appdata 哈希推导与参数目录。
/// </summary>
internal static class PerceptionDaemonCliClient {
    private const int PollIntervalMs = 50;
    private const int HealthTimeoutMs = 250;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(PollIntervalMs);
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromMilliseconds(HealthTimeoutMs);
    private static readonly HttpClient s_http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static Process? s_daemonProcess;

    /// <summary>确保 daemon 可用（环境变量覆盖 → 复用已有 → 自动拉起并轮询健康）。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>端点与可用性。</returns>
    public static async Task<PerceptionDaemonCliEndpoint> EnsureAvailableAsync(CancellationToken cancellationToken) {
        var overrideUrl = Environment.GetEnvironmentVariable(PerceptionDaemonRoutes.EndpointEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideUrl)) {
            var endpoint = overrideUrl.Trim().TrimEnd('/');
            if (await IsHealthyAsync(endpoint, null, cancellationToken).ConfigureAwait(false)) {
                return new PerceptionDaemonCliEndpoint(endpoint, true, "env-override");
            }
            return new PerceptionDaemonCliEndpoint(endpoint, false, "env-override-unhealthy");
        }

        var appData = AppDataConstants.Paths.JccDirectory;
        var port = PerceptionDaemonRoutes.ComputePort(FeatureFlagCatalog.GetInt("PerceptionDaemon.Port"), appData);
        var appDataHash = PerceptionDaemonRoutes.ComputeAppDataHash(appData);
        var url = PerceptionDaemonRoutes.BuildBaseUrl(port);
        if (await IsHealthyAsync(url, appDataHash, cancellationToken).ConfigureAwait(false)) {
            return new PerceptionDaemonCliEndpoint(url, true, "reused");
        }

        var exePath = FindExecutable();
        if (exePath is null) {
            return new PerceptionDaemonCliEndpoint(url, false, "executable-not-found");
        }
        var launchPath = PrepareLaunchPath(exePath);
        if (!StartDaemon(launchPath, port, appDataHash)) {
            return new PerceptionDaemonCliEndpoint(url, false, "spawn-failed");
        }

        var budget = FeatureFlagCatalog.GetTimeSpan("PerceptionDaemon.StartupTimeoutMs");
        var deadline = DateTimeOffset.UtcNow + budget;
        while (DateTimeOffset.UtcNow < deadline) {
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            if (await IsHealthyAsync(url, appDataHash, cancellationToken).ConfigureAwait(false)) {
                return new PerceptionDaemonCliEndpoint(url, true, "started");
            }
        }
        return new PerceptionDaemonCliEndpoint(url, false, "startup-timeout");
    }

    private static async Task<bool> IsHealthyAsync(string baseUrl, string? expectedAppDataHash, CancellationToken cancellationToken) {
        try {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(HealthTimeout);
            using var response = await s_http.GetAsync($"{baseUrl}{PerceptionDaemonRoutes.Health}", timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            var json = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            var health = RelaxedJsonSerializer.Deserialize<PerceptionDaemonHealthResponse>(json, PerceptionDaemonJsonContext.Default);
            if (health is not { Status: "ok" }) return false;
            return expectedAppDataHash is null
                || string.Equals(health.AppDataHash, expectedAppDataHash, StringComparison.OrdinalIgnoreCase);
        } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) {
            return false;
        }
    }

    private static bool StartDaemon(string launchPath, int port, string appDataHash) {
        try {
            var args = string.Join(' ', new[] {
                "--port", port.ToString(CultureInfo.InvariantCulture),
                "--app-data-hash", appDataHash,
                "--tick-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.TickMs").ToString(CultureInfo.InvariantCulture),
                "--idle-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.IdleTimeoutMs").ToString(CultureInfo.InvariantCulture),
                "--default-interval-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.DefaultIntervalMs").ToString(CultureInfo.InvariantCulture),
                "--min-interval-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.MinIntervalMs").ToString(CultureInfo.InvariantCulture),
                "--max-interval-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.MaxIntervalMs").ToString(CultureInfo.InvariantCulture),
                "--default-ttl-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.DefaultTtlMs").ToString(CultureInfo.InvariantCulture),
                "--min-ttl-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.MinTtlMs").ToString(CultureInfo.InvariantCulture),
                "--max-ttl-ms", FeatureFlagCatalog.GetLong("PerceptionDaemon.MaxTtlMs").ToString(CultureInfo.InvariantCulture),
                "--max-watches", FeatureFlagCatalog.GetInt("PerceptionDaemon.MaxWatches").ToString(CultureInfo.InvariantCulture),
                "--max-content-bytes", FeatureFlagCatalog.GetInt("PerceptionDaemon.MaxContentBytes").ToString(CultureInfo.InvariantCulture),
            });
            var startInfo = new ProcessStartInfo {
                FileName = launchPath,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(launchPath) ?? AppContext.BaseDirectory,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            s_daemonProcess = Process.Start(startInfo);
            return s_daemonProcess is not null;
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) {
            TerminalHelper.WriteError($"启动 jccperception 失败: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static string? FindExecutable() {
        var fileName = OperatingSystem.IsWindows() ? "jccperception.exe" : "jccperception";
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var tfmDir = new DirectoryInfo(baseDir);
        if (tfmDir.Parent?.Parent?.Parent is { } binRoot
            && string.Equals(tfmDir.Parent.Parent.Name, "JoinCode", StringComparison.OrdinalIgnoreCase)) {
            var configs = new[] { tfmDir.Parent.Name, "Debug", "Release" }.Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var config in configs) {
                var candidate = Path.Combine(binRoot.FullName, "PerceptionDaemon", config, tfmDir.Name, fileName);
                if (File.Exists(candidate)) return candidate;
            }
        }
        var sameDir = Path.Combine(baseDir, fileName);
        return File.Exists(sameDir) ? sameDir : null;
    }

    private static string PrepareLaunchPath(string exePath) {
        var sourceDir = Path.GetDirectoryName(exePath);
        if (sourceDir is null) return exePath;
        var normalized = sourceDir.Replace('\\', '/');
        if (!normalized.Contains("/artifacts/bin/PerceptionDaemon/", StringComparison.OrdinalIgnoreCase)
            && !normalized.Contains("/artifacts/bin/JoinCode/", StringComparison.OrdinalIgnoreCase)) return exePath;

        try {
            var exeInfo = new FileInfo(exePath);
            var assemblyPath = Path.ChangeExtension(exePath, ".dll");
            var assemblyStamp = File.Exists(assemblyPath)
                ? $"-{new FileInfo(assemblyPath).Length:x8}-{new FileInfo(assemblyPath).LastWriteTimeUtc.Ticks:x}"
                : string.Empty;
            var fingerprint = $"{exeInfo.Length:x8}-{exeInfo.LastWriteTimeUtc.Ticks:x}{assemblyStamp}";
            var targetDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "jcc", "perception-daemon", fingerprint);
            var targetExe = Path.Combine(targetDir, Path.GetFileName(exePath));
            if (!File.Exists(targetExe)) {
                Directory.CreateDirectory(targetDir);
                foreach (var sourceFile in Directory.GetFiles(sourceDir, "*", SearchOption.TopDirectoryOnly)) {
                    var name = Path.GetFileName(sourceFile);
                    if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
                    var dest = Path.Combine(targetDir, name);
                    if (!File.Exists(dest)) File.Copy(sourceFile, dest, overwrite: true);
                }
            }
            return targetExe;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            TerminalHelper.WriteError($"准备 daemon 运行副本失败，回退构建输出: {ex.Message}");
            return exePath;
        }
    }
}