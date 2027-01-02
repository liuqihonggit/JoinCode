namespace JoinCode.Hub;

/// <summary>
/// jcchub.exe 入口点 — 多 Agent 中央服务器独立进程。
/// 加载 settings.json 配置、初始化 Provider 注册表、启动 AgentHubServer。
/// 支持 settings.json 热重载 — IFileSystemWatcher 监听变更后自动重新加载 Provider 配置。
/// </summary>
internal static class Program {
    private const int DefaultPort = 3457;
    private const string DefaultHost = "localhost";

    private static async Task<int> Main(string[] args) {
        if (ProtocolEntry.TryHandle(args, JccProtocolDocument.ProtocolText, out var protocolExitCode, includeHelpAndCompletion: true, includeConfigAndObject: true)) return protocolExitCode;
        PortNumber? port = null;
        var host = DefaultHost;
        ParseHostAndPort(args, ref port, ref host);
        var effectivePort = port ?? PortNumber.From(DefaultPort);

        var fs = FileSystemFactory.Create();
        // ADR 0176 树状布局：vendor/模型配置在 providers_llm/{profile}/ 子文件里；唯一来源是 AgentHubServer.BuildCatalog
        var settings = await SettingsLoader.LoadUserSettingsFromDirAsync(
            fs, AppDataConstants.Paths.JccDirectory).ConfigureAwait(false) ?? new SettingsJson();
        var policySettings = await SettingsLoader.LoadPolicySettingsAsync(fs).ConfigureAwait(false);
        var managedHeadersHelper = ManagedPolicyResolver.ResolveManagedCustomHeadersHelper(policySettings);
        var providerRegistry = ProviderDefinitionRegistry.Create(new ModelConfigLoader(), fs);

        using var loggerFactory = LoggerFactory.Create(builder => {
            builder.AddSimpleConsole(options => {
                options.SingleLine = true;
                options.TimestampFormat = "HH:mm:ss ";
            });
        });
        var logger = loggerFactory.CreateLogger<AgentHubServer>();

        await using var server = new AgentHubServer(settings, providerRegistry, port, host, logger, managedHeadersHelper);
        server.Start();
        Console.WriteLine($"[jcchub] AgentHubServer 已启动 — http://{host}:{effectivePort.Value}");
        Console.WriteLine($"[jcchub] Providers: {server.Catalog.GetProviderNames().Count}, Agents: 0");
        Console.WriteLine("[jcchub] 按 Ctrl+C 停止服务器");

        using var reloadCts = new CancellationTokenSource();
        var (watchers, subscriptions) = CreateReloadWatchers(fs, server, reloadCts, logger);
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => {
            e.Cancel = true;
            cts.Cancel();
            reloadCts.Cancel();
        };
        try {
            await Task.Delay(Timeout.Infinite, cts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
        }

        Console.WriteLine("[jcchub] 正在停止服务器...");
        foreach (var subscription in subscriptions) {
            subscription.Dispose();
        }
        foreach (var watcher in watchers) {
            await watcher.DisposeAsync().ConfigureAwait(false);
        }
        await server.StopAsync(CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine("[jcchub] 服务器已停止");
        return 0;
    }

    private static void ParseHostAndPort(string[] args, ref PortNumber? port, ref string host) {
        for (var i = 0; i < args.Length; i++) {
            if (args[i] == "--port" && i + 1 < args.Length && PortNumber.TryParse(args[i + 1], out var parsedPort)) {
                port = parsedPort;
                i++;
            } else if (args[i] == "--host" && i + 1 < args.Length) {
                host = args[i + 1];
                i++;
            }
        }
    }

    private static (List<IFileSystemWatcher> Watchers, List<IDisposable> Subscriptions) CreateReloadWatchers(
        IFileSystem fs, AgentHubServer server, CancellationTokenSource reloadCts, ILogger<AgentHubServer> logger) {
        var settingsPath = Path.Combine(AppDataConstants.Paths.JccDirectory, AppDataConstants.SettingsFileName);
        var settingsDir = Path.GetDirectoryName(settingsPath) ?? AppDataConstants.Paths.JccDirectory;
        var watchers = new List<IFileSystemWatcher>();
        var watcherSubscriptions = new List<IDisposable>();
        try {
            if (!fs.DirectoryExists(settingsDir)) fs.CreateDirectory(settingsDir);
            var watchTargets = new List<(string Base, string Entry)> {
                (settingsDir, AppDataConstants.SettingsFileName),
                (settingsDir, AppDataConstants.AuthFileName),
            };
            var managedPath = SettingsLoader.GetManagedSettingsPath();
            var managedDir = Path.GetDirectoryName(managedPath);
            if (!string.IsNullOrEmpty(managedDir) && fs.DirectoryExists(managedDir)) {
                watchTargets.Add((managedDir, Path.GetFileName(managedPath)));
            }
            foreach (var (dir, fileName) in watchTargets.Distinct()) {
                var watcher = fs.Watch(dir, fileName);
                watcherSubscriptions.Add(watcher.SubscribeDebouncedChanged(async (_, _) => {
                    try {
                        await server.ReloadProvidersAsync(reloadCts.Token).ConfigureAwait(false);
                    } catch (OperationCanceledException) {
                    } catch (Exception ex) {
                        logger.LogError(ex, "[jcchub] 热重载失败");
                    }
                }));
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
        } catch (Exception ex) {
            logger.LogWarning(ex, "[jcchub] 热重载监听初始化失败，跳过热重载");
        }
        return (watchers, watcherSubscriptions);
    }
}
