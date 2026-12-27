namespace JoinCode;

/// <summary>
/// Hub 进程启动协调器 — 引擎层共享的独立职责（CLI 入口与 GUI 宿主都在启动阶段调用）：
/// 查找 jcchub.exe、解析稳定启动路径、增量物化副本、清理旧副本、健康探测与拉起。
/// <para>由 CLI Program 与 GUI 会话组装在启动阶段调用；进程句柄有意常驻到当前进程退出。</para>
/// </summary>
internal static class HubLaunchCoordinator {
    /// <summary>自动拉起的 jcchub.exe 进程句柄 — 有意常驻，由操作系统在进程退出时回收。</summary>
    private static Process? _hubProcess;

    /// <summary>
    /// ADR 0155: 注册当前 jcc 实例到 Hub 服务端 — 自动注册+心跳+SSE消息接收。
    /// 退出时通过 DisposeAsync 自动注销。
    /// <para>显式指定端点（JCC_ENDPOINT / --settings 声明 endpoint）时不接触 Hub。</para>
    /// </summary>
    internal static async Task<Api.Chat.HubAgentClient?> RegisterHubAgentAsync(CommandLineOptions options, IFileSystem fs) {
        if (await App.Builder.EngineApplicationBuilder.HasExplicitEndpointAsync(options, fs).ConfigureAwait(false))
            return null;

        try {
            using var healthClient = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("HubLaunchCoordinator.TimeoutMs") };
            var healthResponse = await healthClient.GetAsync("http://localhost:3457/health").ConfigureAwait(false);
            if (!healthResponse.IsSuccessStatusCode) return null;

            var agentId = Api.Chat.HubAgentClient.GenerateAgentId();
            var agent = new Api.Chat.HubAgentClient(AgentId.From(agentId), capabilities: []);
            var registered = await agent.RegisterAsync().ConfigureAwait(false);
            if (!registered) return null;

            agent.StartBackgroundTasks();
            if (Diag.IsDebugLog)
                Console.Error.WriteLine($"[HUB] Agent 已注册: {agentId}");
            return agent;
        } catch (Exception ex) {
            // Hub 没起 / 握手超时属于常见形态（-p 单次调用根本不需要 Hub），
            // 由上层在「真需要 Hub 却不可达」时给出可行动的错误，这里不再重复喊。
            Diag.WriteLine($"[HUB] Agent 注册失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 查找 jcchub.exe — 发布布局与 jcc 同目录；开发布局在 artifacts/bin/Hub/{Config}/{TFM}/。
    /// </summary>
    private static string? FindHubExecutable() {
        var baseDir = AppContext.BaseDirectory;
        var sameDir = Path.Combine(baseDir, "jcchub.exe");
        if (File.Exists(sameDir))
            return sameDir;

        var tfmDir = new DirectoryInfo(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (tfmDir.Parent?.Parent?.Parent is not { } binRoot
            || !string.Equals(tfmDir.Parent.Parent.Name, "JoinCode", StringComparison.OrdinalIgnoreCase))
            return null;

        foreach (var config in new[] { tfmDir.Parent.Name, "Debug", "Release" }.Distinct(StringComparer.OrdinalIgnoreCase)) {
            var candidate = Path.Combine(binRoot.FullName, "Hub", config, tfmDir.Name, "jcchub.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>hub 的启动路径，以及它是否是「离开构建输出」的稳定副本。</summary>
    private readonly record struct HubLaunch(string Path, bool IsStableCopy);

    /// <summary>
    /// 解析 jcchub 的实际启动路径 — 开发布局下先固化到不随构建重建的稳定目录。
    /// <para>
    /// 为什么不能直连构建输出跑常驻 hub：
    /// ① 常驻 hub 加载并锁定 178 个 DLL，`dotnet build` 复制同名文件直接失败
    ///    （真机：MSB3027「文件被 jcchub(28904) 锁定」，重试 10 次后构建中断，整个仓库编不出来）；
    /// ② 每次重建后常驻 hub 都是旧版本，只能杀掉重启，于是「Hub 冷启动 1.7s」被反复支付 ——
    ///    这是 `jcc -p` 在开发机上忽快忽慢的主因。
    /// 固化到 %LOCALAPPDATA%\jcc\hub\{指纹}\ 后，指纹不变就一直复用同一个常驻 hub。
    /// </para>
    /// </summary>
    private static HubLaunch ResolveHubLaunchPath(string hubExePath) {
        var hubDir = Path.GetDirectoryName(hubExePath);
        if (hubDir is null)
            return new HubLaunch(hubExePath, false);

        // 发布布局（安装目录）：不会被重建，也没有文件锁问题 —— 直接跑
        if (!IsBuildOutputLayout(hubDir))
            return new HubLaunch(hubExePath, false);

        try {
            var target = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "jcc", "hub", ComputeHubFingerprint(hubDir));
            var targetExe = Path.Combine(target, "jcchub.exe");

            if (!File.Exists(targetExe)) {
                var swMaterialize = PerfTimer.Start("  Hub 物化复制");
                MaterializeHubCopy(hubDir, target);
                swMaterialize?.Stop();
            }

            return new HubLaunch(targetExe, true);
        } catch (Exception ex) {
            // 复制失败退回构建输出 —— 慢一点、可能锁文件，但绝不因此让 jcc 起不来
            Diag.WriteLine($"[HUB] 稳定目录准备失败，退回构建输出: {ex.Message}");
            return new HubLaunch(hubExePath, false);
        }
    }

    /// <summary>
    /// 把构建输出里的 hub 复制进稳定目录，并清理旧指纹副本。
    /// <para>
    /// 拆成独立方法是为了把 <see cref="ResolveHubLaunchPath"/> 的 if 嵌套压回 2 层（JCC1009）。
    /// </para>
    /// </summary>
    private static void MaterializeHubCopy(string sourceDir, string targetDir) {
        Directory.CreateDirectory(targetDir);

        // 并行复制：这堆文件是 400+ 个小文件（合计 200MB），串行 File.Copy 的时间几乎全花在
        // 逐文件的 open/close/安全描述符检查上，而不是搬字节。PLINQ 能把这段摊到多核
        // （JCC6009 要求链式写法，不用 Parallel.For）。
        //
        // 增量物化：每次构建后指纹都变（DLL 最大写入时间变了），若整目录重拷要 10s+。
        // 但 `dotnet build` 只覆盖真正变了的文件，未变文件的大小与写入时间完全一致，
        // 可直接从上一份稳定副本建硬链接（同卷、零字节搬运），只真正复制变化的文件。
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var previousCopies = FindPreviousHubCopies(targetDir);
        var linked = 0;
        var copied = 0;
        var files = Directory.GetFiles(sourceDir, "*", SearchOption.TopDirectoryOnly);
        files
            .AsParallel()
            .WithDegreeOfParallelism(Math.Max(2, Environment.ProcessorCount))
            .ForAll(file => {
                var name = Path.GetFileName(file);
                var dest = Path.Combine(targetDir, name);
                if (File.Exists(dest))
                    return;

                if (previousCopies.Count > 0 && TryLinkUnchangedFile(previousCopies, name, file, dest)) {
                    Interlocked.Increment(ref linked);
                    return;
                }

                File.Copy(file, dest, overwrite: false);
                Interlocked.Increment(ref copied);
            });

        Diag.WriteLine($"[HUB] 物化耗时 {stopwatch.ElapsedMilliseconds}ms（硬链接 {linked} / 复制 {copied}）");

        Diag.WriteLine($"[HUB] 已固化 hub 副本: {targetDir}（{files.Length} 个文件）");

        // 清掉旧指纹的副本（每个 18MB，不清理会越堆越多）。
        var root = Path.GetDirectoryName(targetDir);
        if (root is null)
            return;
        CleanupStaleHubCopies(root, targetDir);
    }

    /// <summary>
    /// 清理旧指纹的 hub 副本；仍被旧 hub 占用的目录删不掉，记录后忽略（下次运行还会再试）。
    /// </summary>
    private static void CleanupStaleHubCopies(string root, string targetDir) {
        foreach (var stale in Directory.EnumerateDirectories(root)) {
            if (string.Equals(stale, targetDir, StringComparison.OrdinalIgnoreCase))
                continue;

            // 递归删除遇到被占用的文件会「删一半再抛异常」，把正在运行的旧 hub 拆坏。
            // 先判占用，整目录跳过；下次没进程用它时再清。
            if (IsHubCopyInUse(stale)) {
                Diag.WriteLine($"[HUB] 旧副本仍被进程占用，跳过删除 {stale}");
                continue;
            }

            try {
                Directory.Delete(stale, recursive: true);
            } catch (IOException ex) {
                Diag.WriteLine($"[HUB] 旧副本仍被占用，跳过删除 {stale}: {ex.Message}");
            } catch (UnauthorizedAccessException ex) {
                Diag.WriteLine($"[HUB] 旧副本无权限删除，跳过 {stale}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 判断某份稳定副本是否正被 jcchub 进程使用（以进程主模块路径落在该目录为准）。
    /// </summary>
    private static bool IsHubCopyInUse(string dir) {
        var prefix = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcessesByName("jcchub")) {
            using (process) {
                try {
                    var path = process.MainModule?.FileName;
                    if (path is not null
                        && Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return true;
                } catch (Exception ex) {
                    Diag.WriteLine($"[HUB] 读取进程主模块失败: {ex.Message}");
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Win32 硬链接 — .NET 未提供托管 API；同卷建链接只花元数据时间，不搬字节。
    /// </summary>
    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

    /// <summary>
    /// 找同一父目录下的其它稳定副本 — 作为增量物化的硬链接来源，按最近写入倒序。
    /// <para>
    /// 要遍历全部候选而不是只取最新一个：正在被旧 hub 使用的副本可能不完整
    /// （历史上被递归删除删掉过一部分），逐文件回退才能拿到真正的未变文件。
    /// </para>
    /// </summary>
    private static List<string> FindPreviousHubCopies(string targetDir) {
        var root = Path.GetDirectoryName(targetDir);
        if (root is null)
            return [];

        return Directory.EnumerateDirectories(root)
            .Where(dir => !string.Equals(dir, targetDir, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(dir => new DirectoryInfo(dir).LastWriteTimeUtc)
            .ToList();
    }

    /// <summary>
    /// 源文件与上一份副本逐字节一致时，用硬链接代替复制（同卷、零搬运）。
    /// <para>
    /// 判定只用「大小 + 最后写入时间」：`dotnet build` 对未变文件不重写，这两个值保持原样；
    /// 一旦该文件被重新编译，写入时间必然变化，退回真实复制。建立硬链接失败（跨卷/权限/文件被独占）
    /// 时返回 false，由调用方回退到 <see cref="File.Copy(string, string, bool)"/>，不影响正确性。
    /// </para>
    /// </summary>
    private static bool TryLinkUnchangedFile(
        IReadOnlyList<string> previousDirs, string name, string sourceFile, string destFile) {
        var source = new FileInfo(sourceFile);
        foreach (var previousDir in previousDirs) {
            var previousFile = Path.Combine(previousDir, name);
            try {
                var previous = new FileInfo(previousFile);
                if (!previous.Exists
                    || previous.Length != source.Length
                    || previous.LastWriteTimeUtc != source.LastWriteTimeUtc)
                    continue;

                if (CreateHardLink(destFile, previousFile, IntPtr.Zero))
                    return true;

                Diag.WriteLine($"[HUB] 硬链接失败 {name}: Win32={Marshal.GetLastWin32Error()}");
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) {
                Diag.WriteLine($"[HUB] 硬链接失败 {name}: {ex.Message}");
            }
        }

        return false;
    }

    /// <summary>
    /// 判断目录是否为构建输出（会被 `dotnet build` 覆盖）。
    /// <para>
    /// 不能用「hub 与 jcc 是否同目录」来判：开发布局里 jcchub.exe 也会被复制进 JoinCode 的输出目录，
    /// 同目录反而正是最需要固化的情况（否则常驻 hub 锁住 DLL，构建直接失败）。
    /// </para>
    /// </summary>
    private static bool IsBuildOutputLayout(string dir) {
        var normalized = dir.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        var sep = Path.DirectorySeparatorChar;

        // 本仓库构建输出：<repo>\artifacts\bin\<Project>\<Config>\<TFM>\
        if (normalized.Contains($"{sep}artifacts{sep}bin{sep}", StringComparison.OrdinalIgnoreCase))
            return true;

        // 默认布局：<repo>\<Project>\bin\<Config>\<TFM>\
        return normalized.Contains($"{sep}bin{sep}Debug{sep}", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains($"{sep}bin{sep}Release{sep}", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// hub 目录指纹 — DLL 数量 + 最大写入时间。构建产物一换指纹就变，旧副本自动失效。
    /// </summary>
    private static string ComputeHubFingerprint(string hubDir) {
        var maxTicks = 0L;
        var count = 0;
        foreach (var file in new DirectoryInfo(hubDir).EnumerateFiles("*.dll")) {
            count++;
            var ticks = file.LastWriteTimeUtc.Ticks;
            if (ticks > maxTicks)
                maxTicks = ticks;
        }

        return $"{count:x}-{maxTicks:x}";
    }

    /// <summary>
    /// 退掉与当前构建不一致的常驻 hub — 否则 3457 被旧进程占着，调试时拿到的是上一次构建的行为。
    /// </summary>
    private static void RetireStaleHub(string? expectedDir) {
        if (expectedDir is null)
            return;

        var expected = Path.GetFullPath(expectedDir).TrimEnd(Path.DirectorySeparatorChar);
        foreach (var process in Process.GetProcessesByName("jcchub")) {
            using (process) {
                try {
                    var path = process.MainModule?.FileName;
                    if (path is null)
                        continue;

                    var dir = Path.GetDirectoryName(path);
                    if (dir is not null
                        && string.Equals(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), expected, StringComparison.OrdinalIgnoreCase))
                        continue;

                    Diag.WriteLine($"[HUB] 退掉旧构建的常驻 hub: {path}");
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                } catch (Exception ex) {
                    Diag.WriteLine($"[HUB] 退掉旧 hub 失败: {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// ADR 0155: 确保 jcchub.exe 已启动 — 检测端口 3457，没有服务则拉起独立进程。
    /// 固定端口 3457，不需要环境变量控制。一切默认。
    /// <para>显式指定端点（JCC_ENDPOINT / --settings 声明 endpoint）时不拉起 Hub。</para>
    /// </summary>
    internal static async Task EnsureHubServerAsync(CommandLineOptions options, IFileSystem fs) {
        if (await App.Builder.EngineApplicationBuilder.HasExplicitEndpointAsync(options, fs).ConfigureAwait(false))
            return;

        const string hubEndpoint = "http://localhost:3457";

        var hubExePath = FindHubExecutable();
        if (hubExePath is null) {
            // 同上：没有 jcchub.exe 不是错误，只有「需要 Hub 又连不上」时才由上层报错并给指引
            Diag.WriteLine($"[HUB] jcchub.exe 未找到（已查找同目录与开发 artifacts/Hub 布局）: {AppContext.BaseDirectory}");
            return;
        }

        var launch = ResolveHubLaunchPath(hubExePath);
        // 顺序很重要：**先探再判，绝不先杀后探**。
        // 旧实现无条件先 RetireStaleHub 再探测，等于每跑一次 jcc 就把别的构建（其他 worktree /
        // 另一个终端里正跑着的 jcc）的 hub 杀掉。多 worktree 并行开发时它们互相行刺：
        // 被杀的一方下一次调用要么重拉 hub（+1.7s），要么撞上 6s 超时直接 exit=1。
        // 真机复现：4 个 worktree 并行时 `-p hi` 正常 2.3s，偶发 38s / 49s / 105s，并出现 exit=1。
        // 判据用 /health 里的 agents：还有 jcc 挂着就说明这是活 hub，动它就是踩别人的脚。
        var liveAgents = await ReadHubAgentsAsync(hubEndpoint).ConfigureAwait(false);
        if (liveAgents is > 0) {
            Diag.WriteLine($"[HUB] 复用正在服务的 hub（agents={liveAgents}），不抢占也不重启");
            return;
        }

        // 空闲的 hub 才允许退场：开发布局下换成当前构建，避免你调新代码却跑旧进程。
        if (liveAgents == 0 && launch.IsStableCopy)
            RetireStaleHub(Path.GetDirectoryName(launch.Path));

        if (await IsHubServerRunningAsync(hubEndpoint).ConfigureAwait(false))
            return;

        await LaunchHubProcessAsync(launch.Path, hubEndpoint).ConfigureAwait(false);
    }

    private static async Task LaunchHubProcessAsync(string launchPath, string hubEndpoint) {
        try {
            // 为什么用 ShellExecute 语义（UseShellExecute=true）而不是 CreateProcess + 重定向：
            // RedirectStandardOutput 只替换子进程自己的 stdout/stderr 槽位，CreateProcess(bInheritHandles=TRUE)
            // 仍会把调用方的标准句柄复制一份进子进程句柄表。hub 是常驻进程，那份副本直到 hub 退出才释放，
            // 于是任何「等管道 EOF」的调用方都会一直阻塞：PowerShell 管道、Node SDK spawn 收输出、CI 日志采集。
            // 真机复现：hub 不在时首跑（需要现拉 hub）挂住 10 分钟以上，hub 已在时同一条命令 558ms。
            // ShellExecuteEx 不传 bInheritHandles，子进程不持有调用方任何句柄，根因消除。
            var psi = new ProcessStartInfo {
                FileName = launchPath,
                WorkingDirectory = Path.GetDirectoryName(launchPath) ?? AppContext.BaseDirectory,
                UseShellExecute = true,
                // ShellExecute 语义下 CreateNoWindow 被忽略，隐藏窗口靠 WindowStyle。
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            // 所有权转移到静态字段：进程本身要常驻，句柄不能随方法返回释放
            // （JCC9305 要求可释放对象有明确归宿，这里是有意持有到进程退出）。
            _hubProcess = Process.Start(psi);
            if (_hubProcess is null) {
                Console.Error.WriteLine("[HUB] 无法启动 jcchub.exe");
                return;
            }

            // 轮询节奏：前 1s 每 25ms 一次（hub 通常在 200ms~2s 内就绪，200ms 的旧节奏光采样就白扔最多 200ms），
            // 之后退到 100ms。
            // 总预算 6s → 12s：超时这条分支后面紧跟的不是「降级运行」而是 LoadConfig 的硬前置失败
            // （真机：`[HUB] jcchub.exe 启动超时（6s），继续执行` 之后立刻 `✖ 致命错误 Hub 服务不可达`，
            // exit=1）。既然等不到就等于失败，那就别在负载高的机器上 6s 就放弃 —— 冷 hub 实测 1.7~3.3s，
            // 叠加 Defender 扫描与并行构建会轻松越过 6s。
            for (var i = 0; i < 150; i++) {
                await Task.Delay(i < 40 ? 25 : 100).ConfigureAwait(false);
                if (await IsHubServerRunningAsync(hubEndpoint).ConfigureAwait(false)) {
                    // 内部生命周期日志不写 stderr：TUI 的 stderr 会落进首屏，用户看到「AgentHubServer 已启动」这种内部行。
                    Diag.WriteLine($"[HUB] AgentHubServer 已启动 — {hubEndpoint}");
                    return;
                }
            }

            Console.Error.WriteLine("[HUB] jcchub.exe 启动超时（12s）");
        } catch (Exception ex) {
            Console.Error.WriteLine($"[HUB] 启动 jcchub.exe 失败: {ex.Message}");
        }
    }

    private static async Task<bool> IsHubServerRunningAsync(string endpoint) {
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("HubLaunchCoordinator.Timeout1Ms") };
            var response = await client.GetAsync($"{endpoint}/health").ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        } catch {
            return false;
        }
    }

    /// <summary>
    /// 读取 hub 当前挂载的 agent 数 — 用来判断「这是别人正在用的活 hub」还是「空闲的旧 hub」。
    /// <para>
    /// 返回 <see langword="null"/> 表示 hub 不可达；返回 0 表示可达但无 agent 挂载（可以安全退场）。
    /// 解析失败按不可达处理：拿不准就当没 hub，宁可多拉一次也不误杀别人的会话。
    /// </para>
    /// </summary>
    /// <param name="endpoint">Hub 基地址。</param>
    /// <returns>挂载的 agent 数；不可达时为 <see langword="null"/>。</returns>
    private static async Task<int?> ReadHubAgentsAsync(string endpoint) {
        try {
            using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("HubLaunchCoordinator.Timeout2Ms") };
            var json = await client.GetStringAsync($"{endpoint}/health").ConfigureAwait(false);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("agents", out var agents)
                && agents.TryGetInt32(out var count)
                    ? count
                    : 0;
        } catch {
            return null;
        }
    }
}