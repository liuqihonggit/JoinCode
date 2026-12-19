namespace GitHubClient.Tests.Process;

/// <summary>
/// GitHubApiClient 动态路由测试（ADR 0229）— 传输失败/限流/滥用侦测自动切换、健康冷却与恢复、开关回退
/// </summary>
[Collection("GitHubApiClientEnv")]
public sealed class GitHubApiClientRoutingTests {
    private const string PrimaryHost = "127.0.0.1";
    private const string FallbackHost = "fallback.example";
    private const string PrimaryUrl = "http://127.0.0.1:1/";
    private const string FallbackUrl = "https://fallback.example/";

    [Fact]
    public async Task SendAsync_PrimaryTransportFailure_SwitchesToFallbackAndSucceeds() {
        using var env = SetEnv(FallbackUrl);
        var handler = new RouteAwareHandler(req =>
            req.RequestUri!.Host == PrimaryHost
                ? throw new HttpRequestException("connection reset")
                : Json(HttpStatusCode.OK, """{"id":1}"""));
        await using var client = CreateClient(handler, PrimaryUrl);

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        handler.RequestUris.Select(u => u.Host).Should().Equal(PrimaryHost, FallbackHost);
    }

    [Fact]
    public async Task SendAsync_PrimaryRateLimitedWithResetFarFuture_SwitchesToFallbackWithoutWaiting() {
        using var env = SetEnv(FallbackUrl);
        var reset = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString();
        var handler = new RouteAwareHandler(req =>
            req.RequestUri!.Host == "api.github.com"
                ? RateLimited(HttpStatusCode.Forbidden, """{"message":"API rate limit exceeded"}""",
                    remaining: "0", reset: reset)
                : Json(HttpStatusCode.OK, "[]"));
        await using var client = CreateClient(handler, "https://api.github.com/");

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        handler.RequestUris.Select(u => u.Host).Should().Equal("api.github.com", FallbackHost);
    }

    [Fact]
    public async Task SendAsync_SecondaryRateLimitWithRetryAfter_SwitchesToFallback() {
        using var env = SetEnv(FallbackUrl);
        var handler = new RouteAwareHandler(req =>
            req.RequestUri!.Host == "api.github.com"
                ? RateLimited(HttpStatusCode.Forbidden,
                    """{"message":"You have exceeded a secondary rate limit. Please wait a few minutes before you try again."}""",
                    retryAfter: "60", remaining: "4999")
                : Json(HttpStatusCode.OK, "[]"));
        await using var client = CreateClient(handler, "https://api.github.com/");

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        handler.RequestUris.Select(u => u.Host).Should().Equal("api.github.com", FallbackHost);
    }

    [Fact]
    public async Task SendAsync_RateLimitedWithoutFallbackAndLongReset_Returns429Immediately() {
        using var env = SetEnv();
        var handler = new RouteAwareHandler(_ =>
            RateLimited(HttpStatusCode.TooManyRequests, """{"message":"rate limited"}""", retryAfter: "120"));
        await using var client = CreateClient(handler, PrimaryUrl);

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(429);
        result.Error.Should().Contain("GitHub rate limit exceeded");
        handler.RequestUris.Should().HaveCount(1);
    }

    [Fact]
    public async Task SendAsync_RateLimitedShortWait_RetriesSameRouteThenSucceeds() {
        using var env = SetEnv();
        var attempts = 0;
        var handler = new RouteAwareHandler(_ =>
            ++attempts == 1
                ? RateLimited(HttpStatusCode.Forbidden, """{"message":"API rate limit exceeded"}""",
                    retryAfter: "0", remaining: "0")
                : Json(HttpStatusCode.OK, "[]"));
        await using var client = CreateClient(handler, PrimaryUrl);

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeTrue();
        handler.RequestUris.Should().HaveCount(2);
    }

    [Fact]
    public async Task SendAsync_AfterFailover_SkipsCoolingRouteAndReturnsAfterCooldown() {
        using var env = SetEnv(FallbackUrl);
        var fakeTime = new FakeTimeProvider { UtcNow = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero) };
        var primaryCalls = 0;
        var handler = new RouteAwareHandler(req => {
            if (req.RequestUri!.Host != PrimaryHost) return Json(HttpStatusCode.OK, "[]");
            return ++primaryCalls == 1
                ? throw new HttpRequestException("connection reset")
                : Json(HttpStatusCode.OK, "[]");
        });
        await using var client = CreateClient(handler, PrimaryUrl, fakeTime);

        (await client.SendAsync(HttpMethod.Get, "repos/o/r")).Success.Should().BeTrue();
        (await client.SendAsync(HttpMethod.Get, "repos/o/r")).Success.Should().BeTrue();
        fakeTime.UtcNow = fakeTime.UtcNow.AddSeconds(31);
        (await client.SendAsync(HttpMethod.Get, "repos/o/r")).Success.Should().BeTrue();

        handler.RequestUris.Select(u => u.Host).Should().Equal(PrimaryHost, FallbackHost, FallbackHost, PrimaryHost);
    }

    [Fact]
    public async Task SendAsync_Plain403PermissionError_DoesNotSwitchRoute() {
        using var env = SetEnv(FallbackUrl);
        var handler = new RouteAwareHandler(req =>
            req.RequestUri!.Host == "api.github.com"
                ? Json(HttpStatusCode.Forbidden, """{"message":"Resource not accessible by integration"}""")
                : Json(HttpStatusCode.OK, "[]"));
        await using var client = CreateClient(handler, "https://api.github.com/");

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(403);
        result.Error.Should().Contain("Resource not accessible by integration");
        handler.RequestUris.Select(u => u.Host).Should().Equal("api.github.com");
    }

    [Fact]
    public async Task SendAsync_DynamicRoutingDisabled_StaysOnPrimaryOnly() {
        using var env = SetEnv(FallbackUrl, dynamicRouting: "0");
        var handler = new RouteAwareHandler(req =>
            req.RequestUri!.Host == PrimaryHost
                ? throw new HttpRequestException("connection reset")
                : Json(HttpStatusCode.OK, "[]"));
        await using var client = CreateClient(handler, PrimaryUrl);

        var result = await client.SendAsync(HttpMethod.Get, "repos/o/r");

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(0);
        result.Error.Should().Contain("端口不可达");
        handler.RequestUris.Select(u => u.Host).Should().Equal(PrimaryHost);
    }

    private static EnvVarScope SetEnv(string? fallbackUrls = null, string? dynamicRouting = null, string? latencyRouting = "0") =>
        EnvVarScope.Set("JCC_GITHUB_TOKEN", "test-token")
            .Add("JCC_GITHUB_API_URL", null)
            .Add("JCC_GITHUB_API_FALLBACK_URLS", fallbackUrls)
            .Add("JCC_GITHUB_API_DYNAMIC_ROUTING", dynamicRouting)
            .Add("JCC_GITHUB_API_LATENCY_ROUTING", latencyRouting);

    private static GitHubApiClient CreateClient(HttpMessageHandler handler, string primaryUrl, TimeProvider? timeProvider = null) {
        var http = new HttpClient(handler) { BaseAddress = new Uri(primaryUrl) };
        return new GitHubApiClient(http, new InMemoryFileSystem(), timeProvider: timeProvider);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage RateLimited(
        HttpStatusCode status,
        string body,
        string? retryAfter = null,
        string? remaining = null,
        string? reset = null) {
        var response = Json(status, body);
        if (retryAfter is not null) response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        if (remaining is not null) response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", remaining);
        if (reset is not null) response.Headers.TryAddWithoutValidation("X-RateLimit-Reset", reset);
        return response;
    }

    private sealed class RouteAwareHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler {
        public List<Uri> RequestUris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            RequestUris.Add(request.RequestUri!);
            try {
                return Task.FromResult(responder(request));
            } catch (Exception ex) {
                return Task.FromException<HttpResponseMessage>(ex);
            }
        }
    }

    private sealed class FakeTimeProvider : TimeProvider {
        public DateTimeOffset UtcNow { get; set; }

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}

/// <summary>共享进程环境变量的测试集合 — 串行执行避免 JCC_GITHUB_* 环境变量在并行类间泄漏</summary>
[CollectionDefinition("GitHubApiClientEnv")]
public sealed class GitHubApiClientEnvCollection;
