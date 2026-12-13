namespace Responses.MockServer;

public sealed class Program {
    private static readonly ManualResetEventSlim ShutdownEvent = new(false);

    public static async Task Main(string[] args) {
        var configPath = ParseArgument(args, "--config") ?? "mockserver.json";
        var portArg = ParseArgument(args, "--port");
        var config = await MockServerConfig.LoadFromFileOrDefault(configPath).ConfigureAwait(true);

        var port = int.TryParse(portArg, out var p) ? p : config.Port;

        Console.WriteLine($"[Responses.MockServer] Config: {configPath}");
        Console.WriteLine($"[Responses.MockServer] Requested Port: {port}");
        Console.WriteLine($"[Responses.MockServer] Scripted turns: {config.ScriptedTurns.Count}");

        var strategy = new ResponsesResponseStrategy(config.ScriptedTurns, config.DefaultResponse, config.EnforceThinkingRoundTrip);
        var cacheSimulator = new PrefixCacheSimulator(
            TokenEstimator.ExtractConversationPrefix,
            TokenEstimator.EstimateFromMessages);

        await using var server = new KestrelMockServer(strategy, cacheSimulator, port, serverName: "Responses");
        server.Models = config.Models;
        server.ShutdownRequested += () => ShutdownEvent.Set();
        await server.StartAsync().ConfigureAwait(true);

        ShutdownEvent.Wait(TimeSpan.FromMinutes(30));

        await server.StopAsync().ConfigureAwait(true);
    }

    private static string? ParseArgument(string[] args, string name)
        => CommandLineParser.ParseArgument(args, name);
}