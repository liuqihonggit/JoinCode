namespace MockAiResponder;

/// <summary>
/// mock_ai_responder — 轮询 MockServer 控制面，按 jcc 请求内容生成模拟 AI 响应并注入。
/// 用法：dotnet run -- --mock-url http://localhost:8080
/// </summary>
internal static class Program {
    private static async Task Main(string[] args) {
        var mockUrl = ParseArg(args, "--mock-url", "http://localhost:8080").TrimEnd('/');
        var controlUrl = mockUrl + "/__control__";
        var pollMs = int.Parse(ParseArg(args, "--poll-ms", "100"));
        var pollInterval = TimeSpan.FromMilliseconds(pollMs);
        var jsonOpts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

        Console.WriteLine($"[Responder] MockServer: {mockUrl}");
        Console.WriteLine($"[Responder] 控制面:   {controlUrl}");
        Console.WriteLine($"[Responder] 轮询间隔: {pollMs}ms");
        Console.WriteLine("[Responder] 就绪，等待 jcc 请求... (Ctrl+C 退出)");
        Console.WriteLine(new string('-', 60));

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        await RunPollingLoopAsync(controlUrl, pollInterval, jsonOpts, cts.Token);
        Console.WriteLine("[Responder] 已退出。");
    }

    private static async Task RunPollingLoopAsync(
        string controlUrl, TimeSpan pollInterval, JsonSerializerOptions jsonOpts, CancellationToken cancellationToken) {
        var lastSeenIndex = -1;
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var resumeCts = new CancellationTokenSource();
        var resumeRequested = false;

        MockServer.Core.SleepWakeMonitor.OnResume(() => {
            Console.WriteLine("[Responder] 检测到系统唤醒，重建连接...");
            resumeRequested = true;
            resumeCts.Cancel();
        });

        try {
            while (!cancellationToken.IsCancellationRequested) {
                try {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, resumeCts.Token);
                    var requests = await http.GetFromJsonAsync<List<CapturedRequestDto>>($"{controlUrl}/requests?since={lastSeenIndex}", jsonOpts, linked.Token);
                    if (requests is null) continue;
                    lastSeenIndex = await InjectRequestsAsync(http, controlUrl, jsonOpts, requests, lastSeenIndex, linked.Token);
                } catch (OperationCanceledException) when (resumeRequested && !cancellationToken.IsCancellationRequested) {
                    http.Dispose();
                    http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                    resumeCts.Dispose();
                    resumeCts = new CancellationTokenSource();
                    resumeRequested = false;
                    lastSeenIndex = -1;
                    Console.WriteLine("[Responder] 连接已重建，继续轮询...");
                    continue;
                } catch (OperationCanceledException) {
                    break;
                } catch (HttpRequestException ex) {
                    Console.Error.WriteLine($"[Responder] 连接失败: {ex.Message} (MockServer 未启动?)");
                } catch (Exception ex) {
                    Console.Error.WriteLine($"[Responder] 错误: {ex.Message}");
                }
                try {
                    await Task.Delay(pollInterval, cancellationToken);
                } catch (OperationCanceledException) {
                    break;
                }
            }
        } finally {
            http.Dispose();
            resumeCts.Dispose();
        }
    }

    private static async Task<int> InjectRequestsAsync(
        HttpClient http, string controlUrl, JsonSerializerOptions jsonOpts,
        List<CapturedRequestDto> requests, int lastSeenIndex, CancellationToken token) {
        var newRequests = requests.OrderBy(r => r.Index).ToList();
        foreach (var req in newRequests) {
            lastSeenIndex = Math.Max(lastSeenIndex, req.Index);
            var (response, description) = IntentMatcher.Generate(req.Body);
            var payload = JsonSerializer.Serialize(response, jsonOpts);
            await http.PostAsync($"{controlUrl}/inject",
                new StringContent(payload, Encoding.UTF8, "application/json"), token);
            var userMsg = IntentMatcher.ExtractLastUserMessage(req.Body);
            var preview = userMsg.Length > 80 ? userMsg[..80] + "..." : userMsg;
            Console.WriteLine($"[#{req.Index}] 用户: {preview}");
            Console.WriteLine($"[#{req.Index}] 回应: {description}");
            Console.WriteLine();
        }
        return lastSeenIndex;
    }

    private static string ParseArg(string[] args, string name, string defaultValue) {
        for (var i = 0; i < args.Length - 1; i++) {
            if (args[i] == name) return args[i + 1];
        }
        return defaultValue;
    }
}
