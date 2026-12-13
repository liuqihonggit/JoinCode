namespace DeepSeek.MockServer;

public sealed class Program {
    private static readonly ManualResetEventSlim ShutdownEvent = new(false);

    public static async Task<int> Main(string[] args) {
        try {
            return await RunAsync(args).ConfigureAwait(true);
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            // 端口占用/绑定失败等启动期错误必须给可读结局，不能以未处理异常栈收场（TASK171 A-2）
            Console.Error.WriteLine($"[FATAL] DeepSeek.MockServer 启动失败: {ex.GetType().Name}: {ex.Message}");
            Console.Error.WriteLine("[FATAL] 若为端口占用，请释放端口或使用 --port 指定其他端口。");
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args) {
        var configPath = ParseArgument(args, "--config") ?? "mockserver.json";
        var portArg = ParseArgument(args, "--port");
        var config = await MockServerConfig.LoadFromFileOrDefault(configPath).ConfigureAwait(true);

        var port = int.TryParse(portArg, out var p) ? p : config.Port;

        Console.WriteLine($"[DeepSeek.MockServer] Config: {configPath}");
        Console.WriteLine($"[DeepSeek.MockServer] Requested Port: {port}");
        Console.WriteLine($"[DeepSeek.MockServer] Scripted turns: {config.ScriptedTurns.Count}");

        var strategy = new DeepSeekResponseStrategy(config.ScriptedTurns, config.DefaultResponse);
        var cacheSimulator = new PrefixCacheSimulator(
            TokenEstimator.ExtractConversationPrefix,
            TokenEstimator.EstimateFromMessages);

        await using var server = new KestrelMockServer(strategy, cacheSimulator, port, serverName: "DeepSeek");
        server.Models = config.Models;
        server.ShutdownRequested += () => ShutdownEvent.Set();
        await server.StartAsync().ConfigureAwait(true);

        ShutdownEvent.Wait(TimeSpan.FromMinutes(30));

        await server.StopAsync().ConfigureAwait(true);
        return 0;
    }

    private static string? ParseArgument(string[] args, string name)
        => CommandLineParser.ParseArgument(args, name);
}