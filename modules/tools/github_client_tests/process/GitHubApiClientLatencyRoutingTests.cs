namespace GitHubClient.Tests.Process;

/// <summary>
/// GitHubApiClient 延迟路由测试（ADR 0230）— 冷启动并发探测、预算内等待首个样本、超预算不阻塞业务、跨进程缓存命中和开关回退
/// </summary>
[Collection("GitHubApiClientEnv")]
public sealed class GitHubApiClientLatencyRoutingTests {
    private const string PrimaryUrl = "https://primary.example/";
    private const string FallbackUrl = "https://fallback.example/";

    [Fact]
    public async Task SendAsync_FastFallbackSample_ProbeSortsFallbackFirst() {
        using var env = SetEnv(latencyRouting: "1");
        var handler = new LatencyHandler(async req => {
            if (req.Method == HttpMethod.Head && req.RequestUri!.Host == "primary.example") {
                await Task.Delay(1000).ConfigureAwait(false);
            }
            return Json(HttpStatusCode.OK, "[]");
        });
        await using var client = CreateClient(handler, PrimaryUrl, new InMemoryFileSystem());

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        var gets = handler.Requests.Where(r => r.Method == HttpMethod.Get).ToList();
        gets.Should().ContainSingle().Which.Uri.Host.Should().Be("fallback.example");
    }

    [Fact]
    public async Task SendAsync_SlowProbesBeyondBudget_SendsBusinessBeforeProbeCompletes() {
        using var env = SetEnv(latencyRouting: "1");
        var headCompleted = 0;
        var handler = new LatencyHandler(async req => {
            if (req.Method == HttpMethod.Head) {
                await Task.Delay(800).ConfigureAwait(false);
                Interlocked.Exchange(ref headCompleted, 1);
            }
            return Json(HttpStatusCode.OK, "[]");
        });
        await using var client = CreateClient(handler, PrimaryUrl, new InMemoryFileSystem());

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        var get = handler.Requests.Where(r => r.Method == HttpMethod.Get).ToList();
        get.Should().ContainSingle().Which.Uri.Host.Should().Be("primary.example");
        Volatile.Read(ref headCompleted).Should().Be(0, "预算耗尽后不应等探测完成才发业务请求");
    }

    [Fact]
    public async Task SendAsync_FreshLatencyCache_AppliesRankingWithoutProbing() {
        using var env = SetEnv(latencyRouting: "1");
        var fs = new InMemoryFileSystem();
        var cacheJson = $$"""
            {"routes":["{{PrimaryUrl}}","{{FallbackUrl}}"],"latencies_ms":[400,20],"measured_at":"{{DateTimeOffset.UtcNow:O}}"}
            """;
        await fs.WriteAllTextAsync(CachePath, cacheJson);
        var handler = new LatencyHandler(_ => Task.FromResult(Json(HttpStatusCode.OK, "[]")));
        await using var client = CreateClient(handler, PrimaryUrl, fs);

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        handler.Requests.Should().NotContain(r => r.Method == HttpMethod.Head, "命中延迟缓存不应再发探测请求");
        handler.Requests.Should().ContainSingle().Which.Uri.Host.Should().Be("fallback.example");
    }

    [Fact]
    public async Task SendAsync_LatencyRoutingDisabled_NoProbeAndPrimaryFirst() {
        using var env = SetEnv(latencyRouting: "0");
        var handler = new LatencyHandler(_ => Task.FromResult(Json(HttpStatusCode.OK, "[]")));
        await using var client = CreateClient(handler, PrimaryUrl, new InMemoryFileSystem());

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        handler.Requests.Should().NotContain(r => r.Method == HttpMethod.Head);
        handler.Requests.Should().ContainSingle().Which.Uri.Host.Should().Be("primary.example");
    }

    private static string CachePath =>
        Path.Combine(JoinCode.Abstractions.Configuration.AppData.AppDataConstants.Paths.GhCacheDirectory, "route_latency.json");

    private static EnvVarScope SetEnv(string latencyRouting) =>
        EnvVarScope.Set("JCC_GITHUB_TOKEN", "test-token")
            .Add("JCC_GITHUB_API_URL", null)
            .Add("JCC_GITHUB_API_FALLBACK_URLS", FallbackUrl)
            .Add("JCC_GITHUB_API_DYNAMIC_ROUTING", "1")
            .Add("JCC_GITHUB_API_LATENCY_ROUTING", latencyRouting);

    private static GitHubApiClient CreateClient(HttpMessageHandler handler, string primaryUrl, InMemoryFileSystem fs) {
        var http = new HttpClient(handler) { BaseAddress = new Uri(primaryUrl) };
        return new GitHubApiClient(http, fs);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class LatencyHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(HttpMethod Method, Uri Uri)> _requests = new();

        public IReadOnlyList<(HttpMethod Method, Uri Uri)> Requests => [.. _requests];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            _requests.Enqueue((request.Method, request.RequestUri!));
            return responder(request);
        }
    }
}
