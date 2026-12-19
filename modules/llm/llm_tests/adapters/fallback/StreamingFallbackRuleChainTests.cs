namespace Llm.Tests.Adapters.Fallback;

/// <summary>
/// P1-3 流式降级配置与具名触发规则链测试。
/// </summary>
public class StreamingFallbackRuleChainTests {
    private static string ValidYaml() => string.Join("\n",
        "schema_version: 1",
        "enabled: true",
        "stream_watchdog_enabled: true",
        "stream_idle_timeout_ms: 90000",
        "non_streaming_timeout_ms: 300000",
        "max_non_streaming_tokens: 64000",
        "max_streaming_retries_before_fallback: 0",
        "fallback_status_codes:",
        "  - 529",
        "  - 503",
        "trigger_chain:",
        "  - user-cancelled",
        "  - connection-error",
        "  - http-status",
        "  - timeout",
        "  - io-error");

    private static StreamingFallbackDecorator CreateDecorator(StreamingFallbackConfig? config = null) {
        var mock = new Mock<IQueryService>();
        return new StreamingFallbackDecorator(mock.Object, config ?? new StreamingFallbackConfig {
            StreamWatchdogEnabled = false,
        });
    }

    [Fact]
    public void Default_LoadsYamlValuesAndTriggerChain() {
        var data = StreamingFallbackData.Default;

        data.Enabled.Should().BeTrue();
        data.StreamWatchdogEnabled.Should().BeTrue();
        data.StreamIdleTimeoutMs.Should().Be(90_000);
        data.NonStreamingTimeoutMs.Should().Be(300_000);
        data.MaxNonStreamingTokens.Should().Be(64_000);
        data.MaxStreamingRetriesBeforeFallback.Should().Be(0);
        data.FallbackStatusCodes.Should().BeEquivalentTo(new[] { 529, 503, 502 });
        data.TriggerChain.Should().Equal("user-cancelled", "connection-error", "http-status", "timeout", "io-error");
    }

    [Fact]
    public void Parse_InvalidConfigs_FailFast() {
        var cases = new[] {
            ValidYaml().Replace("fallback_status_codes:\n  - 529\n  - 503", "fallback_status_codes:\n  - 529\n  - 529"),
            ValidYaml().Replace("fallback_status_codes:\n  - 529\n  - 503", "fallback_status_codes:\n  - 999"),
            ValidYaml().Replace("  - timeout\n", ""),
            ValidYaml().Replace("  - io-error", "  - unknown-rule"),
            ValidYaml().Replace("stream_idle_timeout_ms: 90000", "stream_idle_timeout_ms: 0"),
            ValidYaml().Replace("enabled: true", "enabled: maybe"),
            ValidYaml().Replace("trigger_chain:", "extra: 1\ntrigger_chain:"),
        };
        foreach (var yaml in cases) {
            Action act = () => StreamingFallbackData.Parse(yaml, "test");
            act.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public void DecideFallback_UserCancelled_ShortCircuitsWithRuleId() {
        var decorator = CreateDecorator();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var decision = decorator.DecideFallback(new TimeoutException(), cts.Token);

        decision.ShouldFallback.Should().BeFalse();
        decision.RuleId.Should().Be("user-cancelled");
    }

    [Fact]
    public void DecideFallback_ConnectionError_ShortCircuitsWithRuleId() {
        var decorator = CreateDecorator();

        var decision = decorator.DecideFallback(new HttpRequestException("dns failure"), CancellationToken.None);

        decision.ShouldFallback.Should().BeFalse();
        decision.RuleId.Should().Be("connection-error");
    }

    [Fact]
    public void DecideFallback_StatusCodes_ReturnHttpStatusRuleAndCause() {
        var decorator = CreateDecorator();

        var http = decorator.DecideFallback(
            new HttpRequestException("busy", null, System.Net.HttpStatusCode.ServiceUnavailable), CancellationToken.None);
        var api = decorator.DecideFallback(
            new JoinCode.Abstractions.Exceptions.ApiException("overloaded", statusCode: 529), CancellationToken.None);
        var unmatched = decorator.DecideFallback(
            new HttpRequestException("not found", null, System.Net.HttpStatusCode.NotFound), CancellationToken.None);

        http.ShouldFallback.Should().BeTrue();
        http.RuleId.Should().Be("http-status");
        http.Cause.Should().Be(FallbackCause.Other);
        api.ShouldFallback.Should().BeTrue();
        api.RuleId.Should().Be("http-status");
        api.Cause.Should().Be(FallbackCause.Overloaded529);
        unmatched.ShouldFallback.Should().BeFalse("404 不在 fallback_status_codes 中");
    }

    [Fact]
    public void DecideFallback_TimeoutAndIo_ReturnNamedRules() {
        var decorator = CreateDecorator();

        var timeout = decorator.DecideFallback(new TimeoutException("slow"), CancellationToken.None);
        var io = decorator.DecideFallback(new IOException("reset"), CancellationToken.None);

        timeout.ShouldFallback.Should().BeTrue();
        timeout.RuleId.Should().Be("timeout");
        io.ShouldFallback.Should().BeTrue();
        io.RuleId.Should().Be("io-error");
    }

    [Fact]
    public void DecideFallback_GenericException_NoRule() {
        var decorator = CreateDecorator();

        var decision = decorator.DecideFallback(new InvalidOperationException("bug"), CancellationToken.None);

        decision.ShouldFallback.Should().BeFalse();
        decision.RuleId.Should().BeNull();
    }

    [Fact]
    public void DecideFallback_ChainOrderFromConfig_IsHonored() {
        var decorator = CreateDecorator(new StreamingFallbackConfig {
            StreamWatchdogEnabled = false,
            TriggerChain = ["timeout", "user-cancelled", "connection-error", "http-status", "io-error"],
        });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var decision = decorator.DecideFallback(new TimeoutException(), cts.Token);

        decision.ShouldFallback.Should().BeTrue("配置把 timeout 放在 user-cancelled 之前");
        decision.RuleId.Should().Be("timeout");
    }
}