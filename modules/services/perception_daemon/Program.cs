namespace JoinCode.PerceptionDaemon;

/// <summary>感知独立进程入口 — 加载持久化状态、启动 HTTP 服务并运行评估循环。</summary>
internal static class Program {
    /// <summary>进程主入口。</summary>
    /// <param name="args">启动参数。</param>
    /// <returns>退出码。</returns>
    private static async Task<int> Main(string[] args) {
        if (ProtocolEntry.TryHandle(args, JccProtocolDocument.ProtocolText, out var protocolExitCode, includeHelpAndCompletion: true, includeConfigAndObject: true)) return protocolExitCode;
        Console.OutputEncoding = Encoding.UTF8;
        PerceptionDaemonOptions options;
        try {
            options = PerceptionDaemonOptions.Parse(args);
        } catch (ArgumentException ex) {
            Console.Error.WriteLine($"[PERCEPTION-DAEMON] 参数错误: {ex.Message}");
            Console.Error.WriteLine("用法: jccperception --port <n> [--tick-ms <ms>] [--idle-ms <ms>] [--default-interval-ms <ms>] [--min-interval-ms <ms>] [--max-interval-ms <ms>] [--default-ttl-ms <ms>] [--min-ttl-ms <ms>] [--max-ttl-ms <ms>] [--max-watches <n>] [--max-content-bytes <n>] [--app-data-hash <hash>]");
            return 2;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) => {
            eventArgs.Cancel = true;
            cts.Cancel();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => cts.Cancel();

        var host = new PerceptionDaemonHost(options, FileSystemFactory.Create());
        host.Load();
        var server = new PerceptionDaemonHttpServer(host, options);
        try {
            server.Start();
        } catch (Exception ex) {
            await server.DisposeAsync().ConfigureAwait(false);
            Console.Error.WriteLine($"[PERCEPTION-DAEMON] HTTP 监听启动失败 port={options.Port.Value}: {ex.GetType().Name}: {ex.Message}");
            return 3;
        }

        Console.WriteLine($"[PERCEPTION-DAEMON] started pid={Environment.ProcessId} port={options.Port.Value} state={options.StateFilePath}");
        try {
            await host.RunAsync(cts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            // 正常退出
        } finally {
            await server.DisposeAsync().ConfigureAwait(false);
            host.Persist();
            Console.WriteLine($"[PERCEPTION-DAEMON] stopped pid={Environment.ProcessId}");
        }
        return 0;
    }
}