namespace Hands.Tests.Web;

/// <summary>
/// 域名安全门闸测试 — 基类公共行为（缓存/异常）、中间件门闸链语义与 AnthropicDomainGate 响应解析。
/// </summary>
public sealed class WebDomainGateTests {
    private sealed class StubDomainGate(
        DomainCheckResult result,
        bool isAvailable = true,
        int priority = 100,
        bool throwOnCheck = false,
        IWebFetchCache? cache = null,
        string name = "Stub") : WebDomainGateBase(cache) {
        public int CoreCallCount { get; private set; }

        public override string Name => name;

        public override int Priority => priority;

        public override bool IsAvailable => isAvailable;

        protected override Task<DomainCheckResult> CheckCoreAsync(string domain, CancellationToken cancellationToken) {
            CoreCallCount++;
            if (throwOnCheck) throw new InvalidOperationException("boom");
            return Task.FromResult(result);
        }
    }

    #region WebDomainGateBase

    [Fact]
    public async Task CheckAsync_Allowed_CachesAndSkipsSecondCoreCall() {
        var cache = new WebFetchCache();
        await using var gate = new StubDomainGate(DomainCheckResult.Allowed, cache: cache);

        var first = await gate.CheckAsync("example.com").ConfigureAwait(true);
        var second = await gate.CheckAsync("example.com").ConfigureAwait(true);

        first.Should().Be(DomainCheckResult.Allowed);
        second.Should().Be(DomainCheckResult.Allowed);
        gate.CoreCallCount.Should().Be(1);
    }

    [Fact]
    public async Task CheckAsync_Blocked_IsNotCached() {
        var cache = new WebFetchCache();
        await using var gate = new StubDomainGate(DomainCheckResult.Blocked, cache: cache);

        await gate.CheckAsync("blocked.example").ConfigureAwait(true);
        await gate.CheckAsync("blocked.example").ConfigureAwait(true);

        gate.CoreCallCount.Should().Be(2);
    }

    [Fact]
    public async Task CheckAsync_TwoGatesShareCache_ButDoNotShareAllowedResult() {
        var cache = new WebFetchCache();
        await using var gateA = new StubDomainGate(DomainCheckResult.Allowed, cache: cache, name: "GateA");
        await using var gateB = new StubDomainGate(DomainCheckResult.Allowed, cache: cache, name: "GateB");

        await gateA.CheckAsync("example.com").ConfigureAwait(true);
        await gateB.CheckAsync("example.com").ConfigureAwait(true);

        gateA.CoreCallCount.Should().Be(1);
        gateB.CoreCallCount.Should().Be(1);
    }

    [Fact]
    public async Task CheckAsync_CoreThrows_ReturnsCheckFailed() {
        await using var gate = new StubDomainGate(DomainCheckResult.Allowed, throwOnCheck: true);
        var result = await gate.CheckAsync("example.com").ConfigureAwait(true);
        result.Should().Be(DomainCheckResult.CheckFailed);
    }

    #endregion

    #region WebDomainCheckMiddleware

    [Fact]
    public async Task InvokeAsync_WhenGateBlocked_ShortCircuitsPipeline() {
        var context = new WebContext {
            Url = "https://blocked.example/page",
            UpgradedUrl = "https://blocked.example/page",
            CancellationToken = CancellationToken.None
        };
        var nextCalled = false;
        Task Next(WebContext ctx, CancellationToken ct) {
            nextCalled = true;
            return Task.CompletedTask;
        }

        await using var middleware = new WebDomainCheckMiddleware([new StubDomainGate(DomainCheckResult.Blocked)]);
        await middleware.InvokeAsync(context, Next, CancellationToken.None).ConfigureAwait(true);

        nextCalled.Should().BeFalse();
        context.Host.Should().Be("blocked.example");
        context.DomainCheckResult.Should().Be(DomainCheckResult.Blocked);
        context.Result.Should().NotBeNull();
        context.Result!.Success.Should().BeFalse();
        context.Result.ErrorMessage.Should().Contain("blocked by safety policy");
    }

    [Fact]
    public async Task InvokeAsync_WhenEarlierAllowedAndLaterBlocked_AnyBlockedWins() {
        var context = new WebContext {
            Url = "https://example.com/page",
            UpgradedUrl = "https://example.com/page",
            CancellationToken = CancellationToken.None
        };
        await using var middleware = new WebDomainCheckMiddleware([
            new StubDomainGate(DomainCheckResult.Allowed, priority: 10),
            new StubDomainGate(DomainCheckResult.Blocked, priority: 20)
        ]);
        await middleware.InvokeAsync(context, (ctx, ct) => Task.CompletedTask, CancellationToken.None).ConfigureAwait(true);

        context.DomainCheckResult.Should().Be(DomainCheckResult.Blocked);
    }

    [Fact]
    public async Task InvokeAsync_WhenGateCheckFailed_ContinuesPipeline() {
        var context = new WebContext {
            Url = "https://example.com/page",
            UpgradedUrl = "https://example.com/page",
            CancellationToken = CancellationToken.None
        };
        var nextCalled = false;
        Task Next(WebContext ctx, CancellationToken ct) {
            nextCalled = true;
            return Task.CompletedTask;
        }

        await using var middleware = new WebDomainCheckMiddleware([new StubDomainGate(DomainCheckResult.CheckFailed)]);
        await middleware.InvokeAsync(context, Next, CancellationToken.None).ConfigureAwait(true);

        nextCalled.Should().BeTrue();
        context.DomainCheckResult.Should().Be(DomainCheckResult.CheckFailed);
    }

    [Fact]
    public async Task InvokeAsync_WhenGateUnavailable_ContinuesPipeline() {
        var context = new WebContext {
            Url = "https://example.com/page",
            UpgradedUrl = "https://example.com/page",
            CancellationToken = CancellationToken.None
        };
        var nextCalled = false;
        Task Next(WebContext ctx, CancellationToken ct) {
            nextCalled = true;
            return Task.CompletedTask;
        }

        await using var middleware = new WebDomainCheckMiddleware([
            new StubDomainGate(DomainCheckResult.Blocked, isAvailable: false)
        ]);
        await middleware.InvokeAsync(context, Next, CancellationToken.None).ConfigureAwait(true);

        nextCalled.Should().BeTrue();
        context.DomainCheckResult.Should().Be(DomainCheckResult.CheckFailed);
    }

    #endregion

    #region AnthropicDomainGate

    [Fact]
    public async Task AnthropicGate_CanFetchTrue_ReturnsAllowed() {
        var apiClient = new Mock<IApiClient>();
        apiClient.Setup(c => c.SendAsync(It.IsAny<ApiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content = new StringContent("{\"can_fetch\":true}")
            });
        await using var gate = new AnthropicDomainGate(apiClient.Object, new WebFetchCache());

        var result = await gate.CheckAsync("example.com").ConfigureAwait(true);

        result.Should().Be(DomainCheckResult.Allowed);
        apiClient.Verify(c => c.SendAsync(
            It.Is<ApiRequest>(r => r.Path.Contains("domain_info") && r.Path.Contains("domain=example.com")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AnthropicGate_CanFetchFalse_ReturnsBlocked() {
        var apiClient = new Mock<IApiClient>();
        apiClient.Setup(c => c.SendAsync(It.IsAny<ApiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content = new StringContent("{\"can_fetch\":false}")
            });
        await using var gate = new AnthropicDomainGate(apiClient.Object, new WebFetchCache());

        var result = await gate.CheckAsync("blocked.example").ConfigureAwait(true);

        result.Should().Be(DomainCheckResult.Blocked);
    }

    [Fact]
    public async Task AnthropicGate_HttpFailure_ReturnsCheckFailed() {
        var apiClient = new Mock<IApiClient>();
        apiClient.Setup(c => c.SendAsync(It.IsAny<ApiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
        await using var gate = new AnthropicDomainGate(apiClient.Object, new WebFetchCache());

        var result = await gate.CheckAsync("example.com").ConfigureAwait(true);

        result.Should().Be(DomainCheckResult.CheckFailed);
    }

    #endregion
}