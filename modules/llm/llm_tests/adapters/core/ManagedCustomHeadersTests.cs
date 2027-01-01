namespace Llm.Tests.Adapters;

/// <summary>
/// TASK407 第 32 项 — 企业托管 customHeadersHelper 解析/注入与失败降级。
/// </summary>
public sealed class ManagedCustomHeadersTests {
    [Fact]
    public void Parse_FiltersNonStringAndEmptyNames() {
        var headers = ManagedCustomHeaders.Parse("""{"X-Tenant":"acme","X-Num":1,"":"skip","X-Empty":"  "}""");

        headers.Should().NotBeNull();
        headers!.Should().ContainKey("X-Tenant").WhoseValue.Should().Be("acme");
        headers.Should().ContainKey("X-Empty").WhoseValue.Should().Be("  ");
        headers.Should().NotContainKey("X-Num", "非字符串值不能作为请求头");
        headers.Should().NotContainKey("");
    }

    [Fact]
    public void Parse_InvalidJsonOrEmpty_ReturnsNull() {
        ManagedCustomHeaders.Parse("not-json").Should().BeNull();
        ManagedCustomHeaders.Parse("{}").Should().BeNull();
        ManagedCustomHeaders.Parse("[]").Should().BeNull();
        ManagedCustomHeaders.Parse("   ").Should().BeNull();
    }

    [Fact]
    public async Task GetAsync_ValidHelperOutput_ReturnsHeaders() {
        var process = new Mock<IProcessService>();
        process.Setup(p => p.ExecuteAsync(It.IsAny<ProcessOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessResult {
                ExitCode = 0,
                StandardOutput = """{"X-Acme-Token":"secret","X-Region":"cn"}""",
                StandardError = string.Empty,
                ExecutionTime = TimeSpan.FromMilliseconds(5),
            });

        var headers = await ManagedCustomHeaders.GetAsync("helper-cmd", processService: process.Object);

        headers.Should().NotBeNull();
        headers!["X-Acme-Token"].Should().Be("secret");
        headers["X-Region"].Should().Be("cn");
        process.Verify(p => p.ExecuteAsync(It.Is<ProcessOptions>(o => o.TimeoutMs > 0), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetAsync_RealEchoHelper_ReturnsHeaders() {
        var helper = OperatingSystem.IsWindows()
            ? """echo {"X-Acme":"acme","X-Region":"cn"}"""
            : """echo '{"X-Acme":"acme","X-Region":"cn"}'""";

        var headers = await ManagedCustomHeaders.GetAsync(helper);

        headers.Should().NotBeNull();
        headers!["X-Acme"].Should().Be("acme");
        headers["X-Region"].Should().Be("cn");
    }

    [Fact]
    public async Task GetAsync_NonZeroExit_DegradesToNull() {
        var process = new Mock<IProcessService>();
        process.Setup(p => p.ExecuteAsync(It.IsAny<ProcessOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessResult {
                ExitCode = 1,
                StandardOutput = """{"X-A":"1"}""",
                StandardError = "boom",
                ExecutionTime = TimeSpan.Zero,
            });

        var headers = await ManagedCustomHeaders.GetAsync("bad-helper", processService: process.Object);

        headers.Should().BeNull("helper 失败不能阻断主请求");
    }

    [Fact]
    public async Task GetAsync_NoHelper_DoesNotSpawnProcess() {
        var process = new Mock<IProcessService>();

        var headers = await ManagedCustomHeaders.GetAsync(null, processService: process.Object);

        headers.Should().BeNull();
        process.VerifyNoOtherCalls();
    }

    [Fact]
    public void Apply_AddsHeadersWithoutMutatingRequestBase() {
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost/chat");
        var headers = new Dictionary<string, string> { ["X-Acme-Token"] = "secret", ["X-Bad Header"] = "ignored" };

        ManagedCustomHeaders.Apply(request, headers);

        request.Headers.TryGetValues("X-Acme-Token", out var values).Should().BeTrue();
        values.Should().ContainSingle().Which.Should().Be("secret");
        request.Headers.Select(h => h.Key).Should().Equal("X-Acme-Token");
    }

    [Fact]
    public async Task QueryServiceCore_ExtraHeaders_ReachOutgoingRequest() {
        var handler = new CaptureHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };

        using var response = await QueryServiceBase.SendWithResilienceCoreAsync(
            client, resilientExecutor: null, json: "{}", endpoint: "/chat", operationName: "op",
            ct: CancellationToken.None,
            completionOption: HttpCompletionOption.ResponseContentRead,
            extraHeaders: new Dictionary<string, string> { ["X-Managed-Tenant"] = "acme" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        handler.LastRequest.Should().NotBeNull();
        handler.LastRequest!.Headers.TryGetValues("X-Managed-Tenant", out var values).Should().BeTrue();
        values.Should().ContainSingle().Which.Should().Be("acme");
    }

    private sealed class CaptureHandler : HttpMessageHandler {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }
}
