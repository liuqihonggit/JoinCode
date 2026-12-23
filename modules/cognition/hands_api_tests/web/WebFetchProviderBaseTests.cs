namespace Core.Tests.Web;

/// <summary>
/// WebFetchProviderBase 模板测试 — 通过最小子类验证超时、重试退避、策略短路、URL 校验与 HTTP 失败分类在父类统一处理。
/// </summary>
public sealed class WebFetchProviderBaseTests {
    private sealed class StubFetchProvider : WebFetchProviderBase {
        private readonly Queue<WebFetchResult> _results;

        public StubFetchProvider(params WebFetchResult[] results) : base(null) {
            _results = new Queue<WebFetchResult>(results);
        }

        public int CoreCallCount { get; private set; }

        public override string Name => "Stub";

        public override bool IsAvailable => Available;

        public bool Available { get; init; } = true;

        protected override string? UnavailableReason => "TEST_KEY not configured";

        protected override int MaxAttempts => 3;

        protected override TimeSpan RetryBaseDelay => TimeSpan.Zero;

        protected override TimeSpan RetryMaxDelay => TimeSpan.Zero;

        protected override TimeSpan RequestTimeout => TimeSpan.FromSeconds(5);

        protected override Task<WebFetchResult> FetchCoreAsync(string url, CancellationToken cancellationToken) {
            CoreCallCount++;
            return Task.FromResult(_results.Dequeue());
        }

        public WebFetchResult MapHttpFailure(string url, HttpResponseMessage response) => CreateHttpFailure(url, response);
    }

    private static WebFetchResult Failure(WebFetchFailureKind kind) => new(false, "https://example.com", ErrorMessage: kind.ToString(), FailureKind: kind);

    [Fact]
    public async Task FetchAsync_TransientThenSuccess_RetriesAndStampsProviderName() {
        await using var provider = new StubFetchProvider(
            Failure(WebFetchFailureKind.Transient),
            Failure(WebFetchFailureKind.RateLimited),
            new WebFetchResult(true, "https://example.com", Content: "ok", StatusCode: 200));

        var result = await provider.FetchAsync("https://example.com");

        result.Success.Should().BeTrue();
        result.ProviderName.Should().Be("Stub");
        provider.CoreCallCount.Should().Be(3);
    }

    [Fact]
    public async Task FetchAsync_PolicyBlocked_DoesNotRetry() {
        await using var provider = new StubFetchProvider(Failure(WebFetchFailureKind.PolicyBlocked));

        var result = await provider.FetchAsync("https://example.com");

        result.Success.Should().BeFalse();
        result.FailureKind.Should().Be(WebFetchFailureKind.PolicyBlocked);
        result.ProviderName.Should().Be("Stub");
        provider.CoreCallCount.Should().Be(1);
    }

    [Fact]
    public async Task FetchAsync_Timeout_RetriesUntilExhausted() {
        await using var provider = new StubFetchProvider(
            Failure(WebFetchFailureKind.Timeout),
            Failure(WebFetchFailureKind.Timeout),
            Failure(WebFetchFailureKind.Timeout));

        var result = await provider.FetchAsync("https://example.com");

        result.FailureKind.Should().Be(WebFetchFailureKind.Timeout);
        provider.CoreCallCount.Should().Be(3);
    }

    [Fact]
    public async Task FetchAsync_Unavailable_ReturnsUnavailableWithoutCoreCall() {
        await using var provider = new StubFetchProvider() { Available = false };

        var result = await provider.FetchAsync("https://example.com");

        result.Success.Should().BeFalse();
        result.FailureKind.Should().Be(WebFetchFailureKind.Unavailable);
        result.ErrorMessage.Should().Contain("TEST_KEY");
        provider.CoreCallCount.Should().Be(0);
    }

    [Fact]
    public async Task FetchAsync_InvalidUrl_ReturnsInvalidUrlWithoutCoreCall() {
        await using var provider = new StubFetchProvider();

        var result = await provider.FetchAsync("ftp://example.com");

        result.Success.Should().BeFalse();
        result.FailureKind.Should().Be(WebFetchFailureKind.InvalidUrl);
        provider.CoreCallCount.Should().Be(0);
    }

    [Fact]
    public async Task FetchAsync_HttpExceptionWithStatus_MapsToPolicyBlockedWithoutRetry() {
        await using var provider = new ThrowingFetchProvider(new HttpRequestException("forbidden", null, HttpStatusCode.Forbidden));

        var result = await provider.FetchAsync("https://example.com");

        result.FailureKind.Should().Be(WebFetchFailureKind.PolicyBlocked);
        result.StatusCode.Should().Be(403);
        provider.CoreCallCount.Should().Be(1);
    }

    [Fact]
    public async Task CreateHttpFailure_ReadsRetryAfterAndStatus() {
        await using var provider = new StubFetchProvider();
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(2));

        var result = provider.MapHttpFailure("https://example.com", response);

        result.FailureKind.Should().Be(WebFetchFailureKind.RateLimited);
        result.StatusCode.Should().Be(429);
        result.RetryAfter.Should().Be(TimeSpan.FromSeconds(2));
        result.ProviderName.Should().Be("Stub");
    }

    private sealed class ThrowingFetchProvider(Exception exception) : WebFetchProviderBase(null) {
        public int CoreCallCount { get; private set; }

        public override string Name => "Stub";

        protected override int MaxAttempts => 3;

        protected override TimeSpan RetryBaseDelay => TimeSpan.Zero;

        protected override TimeSpan RetryMaxDelay => TimeSpan.Zero;

        protected override Task<WebFetchResult> FetchCoreAsync(string url, CancellationToken cancellationToken) {
            CoreCallCount++;
            throw exception;
        }
    }
}