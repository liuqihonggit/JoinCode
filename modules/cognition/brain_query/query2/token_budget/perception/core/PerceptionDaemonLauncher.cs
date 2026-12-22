namespace Core.Query.Perception;

/// <summary>感知独立进程端点与可用性。</summary>
internal sealed record PerceptionDaemonEndpoint(string? BaseUrl, bool Available, string Detail) {
    /// <summary>不可用端点。</summary>
    public static PerceptionDaemonEndpoint Unavailable(string detail) => new(null, false, detail);
}

/// <summary>
/// 感知独立进程拉起器 — 按 appdata 推导端口，真实启动 jccperception.exe 并轮询健康检查；
/// 环境变量 <see cref="PerceptionDaemonRoutes.EndpointEnvironmentVariable"/> 可覆盖端点（测试/手工）。
/// </summary>
internal static class PerceptionDaemonLauncher {
    private const int PollIntervalMs = 50;
    private const int QuickProbeMs = 150;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(PollIntervalMs);
    private static readonly TimeSpan QuickProbe = TimeSpan.FromMilliseconds(QuickProbeMs);
    private static readonly HttpClient s_http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly Lazy<Task<PerceptionDaemonEndpoint>> s_startup =
        new(EnsureStartedCoreAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>确保独立进程可用（每进程只尝试一次，失败降级不阻塞）。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>端点与可用性。</returns>
    public static Task<PerceptionDaemonEndpoint> EnsureStartedAsync(CancellationToken cancellationToken = default) =>
        s_startup.Value.WaitAsync(cancellationToken);

    private static async Task<PerceptionDaemonEndpoint> EnsureStartedCoreAsync() {
        var overrideUrl = Environment.GetEnvironmentVariable(PerceptionDaemonRoutes.EndpointEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideUrl)) {
            var endpoint = overrideUrl.Trim().TrimEnd('/');
            Diag.WriteLine($"[PERCEPTION-DAEMON] endpoint override={endpoint}");
            return new PerceptionDaemonEndpoint(endpoint, true, "env-override");
        }

        var appData = AppDataConstants.Paths.JccDirectory;
        var basePort = FeatureFlagCatalog.GetInt("PerceptionDaemon.Port");
        var port = PerceptionDaemonRoutes.ComputePort(basePort, appData);
        var appDataHash = PerceptionDaemonRoutes.ComputeAppDataHash(appData);
        var url = PerceptionDaemonRoutes.BuildBaseUrl(port);

        if (await TryGetHealthAsync(url, appDataHash, QuickProbe).ConfigureAwait(false) is not null) {
            Diag.WriteLine($"[PERCEPTION-DAEMON] reuse endpoint={url} appDataHash={appDataHash}");
            return new PerceptionDaemonEndpoint(url, true, "reused");
        }

        if (!IsJccHostProcess()) {
            Diag.WriteLine("[PERCEPTION-DAEMON] skip autostart: not jcc host process");
            return new PerceptionDaemonEndpoint(url, false, "not-jcc-host");
        }

        var exePath = FindDaemonExecutable();
        if (exePath is null) {
            Diag.WriteLine("[PERCEPTION-DAEMON] autostart skipped: jccperception executable not found");
            return new PerceptionDaemonEndpoint(url, false, "executable-not-found");
        }

        var launchPath = PrepareLaunchPath(exePath);
        var startupBudget = FeatureFlagCatalog.GetTimeSpan("PerceptionDaemon.StartupTimeoutMs");
        if (!StartDaemon(launchPath, port, appDataHash)) {
            Diag.WriteLine($"[PERCEPTION-DAEMON] autostart failed path={launchPath} port={port}");
            return new PerceptionDaemonEndpoint(url, false, "spawn-failed");
        }

        var deadline = DateTimeOffset.UtcNow + startupBudget;
        while (DateTimeOffset.UtcNow < deadline) {
            await Task.Delay(PollInterval).ConfigureAwait(false);
            var health = await TryGetHealthAsync(url, appDataHash, QuickProbe).ConfigureAwait(false);
            if (health is not null) {
                Diag.WriteLine($"[PERCEPTION-DAEMON] started pid={health.Pid} endpoint={url} appDataHash={appDataHash}");
                return new PerceptionDaemonEndpoint(url, true, "started");
            }
        }

        Diag.WriteLine($"[PERCEPTION-DAEMON] startup timeout path={launchPath} port={port} budgetMs={startupBudget.TotalMilliseconds}");
        return new PerceptionDaemonEndpoint(url, false, "startup-timeout");
    }

    private static bool StartDaemon(string launchPath, int port, string appDataHash) {
        try {
            var args = new[] {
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
            };
            var startInfo = CreateDaemonStartInfo(launchPath, args, OperatingSystem.IsWindows());
            using var process = Process.Start(startInfo);
            return process is not null;
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) {
            Diag.WriteLine($"[PERCEPTION-DAEMON] spawn exception: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 构造脱离父进程标准 IO 的 daemon 启动信息 — Unix 经 sh 后台启动并把 stdin/stdout/stderr 重定向到 /dev/null，
    /// 避免 daemon 继承调用方（测试/CI 的管道）导致父进程等待 EOF 直到 idle 退出。
    /// </summary>
    internal static ProcessStartInfo CreateDaemonStartInfo(string launchPath, IReadOnlyList<string> args, bool isWindows) {
        var workingDirectory = Path.GetDirectoryName(launchPath) ?? AppContext.BaseDirectory;
        if (isWindows) {
            return new ProcessStartInfo {
                FileName = launchPath,
                Arguments = string.Join(' ', args),
                WorkingDirectory = workingDirectory,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }
        var startInfo = new ProcessStartInfo {
            FileName = "/bin/sh",
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("nohup \"$0\" \"$@\" </dev/null >/dev/null 2>&1 &");
        startInfo.ArgumentList.Add(launchPath);
        foreach (var arg in args) {
            startInfo.ArgumentList.Add(arg);
        }
        return startInfo;
    }

    private static async Task<PerceptionDaemonHealthResponse?> TryGetHealthAsync(string baseUrl, string expectedAppDataHash, TimeSpan timeout) {
        try {
            using var cts = new CancellationTokenSource(timeout);
            using var response = await s_http.GetAsync($"{baseUrl}{PerceptionDaemonRoutes.Health}", cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            var health = RelaxedJsonSerializer.Deserialize<PerceptionDaemonHealthResponse>(json, PerceptionDaemonJsonContext.Default);
            return health is { Status: "ok" }
                && string.Equals(health.AppDataHash, expectedAppDataHash, StringComparison.OrdinalIgnoreCase)
                ? health : null;
        } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) {
            return null;
        }
    }

    private static bool IsJccHostProcess() {
        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath)) return false;
        var name = Path.GetFileNameWithoutExtension(processPath);
        return string.Equals(name, "jcc", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindDaemonExecutable() {
        var fs = FileSystemFactory.Create();
        var fileName = OperatingSystem.IsWindows() ? "jccperception.exe" : "jccperception";
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var tfmDir = new DirectoryInfo(baseDir);
        if (tfmDir.Parent?.Parent?.Parent is { } binRoot
            && string.Equals(tfmDir.Parent.Parent.Name, "JoinCode", StringComparison.OrdinalIgnoreCase)) {
            var configs = new[] { tfmDir.Parent.Name, "Debug", "Release" }.Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var config in configs) {
                var candidate = Path.Combine(binRoot.FullName, "PerceptionDaemon", config, tfmDir.Name, fileName);
                if (fs.FileExists(candidate)) return candidate;
            }
        }
        var sameDir = Path.Combine(baseDir, fileName);
        return fs.FileExists(sameDir) ? sameDir : null;
    }

    /// <summary>
    /// 开发布局下把 daemon 输出复制到稳定目录再启动，避免常驻进程锁住构建输出 DLL 导致后续 dotnet build 失败。
    /// 发布布局与 jcc 同目录无需复制。
    /// </summary>
    private static string PrepareLaunchPath(string daemonExePath) {
        var sourceDir = Path.GetDirectoryName(daemonExePath);
        if (sourceDir is null) return daemonExePath;
        var normalized = sourceDir.Replace('\\', '/');
        if (!normalized.Contains("/artifacts/bin/PerceptionDaemon/", StringComparison.OrdinalIgnoreCase)
            && !normalized.Contains("/artifacts/bin/JoinCode/", StringComparison.OrdinalIgnoreCase)) return daemonExePath;

        var fs = FileSystemFactory.Create();
        try {
            var assemblyPath = Path.ChangeExtension(daemonExePath, ".dll");
            var assemblyStamp = fs.FileExists(assemblyPath)
                ? string.Concat("-", fs.GetFileLength(assemblyPath).ToString("x8", CultureInfo.InvariantCulture), "-", fs.GetLastWriteTimeUtc(assemblyPath).Ticks.ToString("x", CultureInfo.InvariantCulture))
                : string.Empty;
            var fingerprint = string.Concat(
                fs.GetFileLength(daemonExePath).ToString("x8", CultureInfo.InvariantCulture),
                "-",
                fs.GetLastWriteTimeUtc(daemonExePath).Ticks.ToString("x", CultureInfo.InvariantCulture),
                assemblyStamp);
            var targetDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "jcc", "perception-daemon", fingerprint);
            var fileName = Path.GetFileName(daemonExePath);
            var targetExe = Path.Combine(targetDir, fileName);
            if (!fs.FileExists(targetExe)) {
                if (!fs.DirectoryExists(targetDir)) fs.CreateDirectory(targetDir);
                foreach (var sourceFile in fs.GetFiles(sourceDir, "*", SearchOption.TopDirectoryOnly)) {
                    var name = Path.GetFileName(sourceFile);
                    if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
                    var destination = Path.Combine(targetDir, name);
                    if (!fs.FileExists(destination)) fs.CopyFile(sourceFile, destination, overwrite: true);
                }
                Diag.WriteLine($"[PERCEPTION-DAEMON] materialized launch copy={targetDir}");
            }
            return targetExe;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            Diag.WriteLine($"[PERCEPTION-DAEMON] materialize failed, fallback to build output: {ex.GetType().Name}: {ex.Message}");
            return daemonExePath;
        }
    }
}