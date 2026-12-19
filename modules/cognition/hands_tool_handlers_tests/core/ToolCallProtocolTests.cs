namespace Hands.ToolHandlers.Tests.Core;

/// <summary>DSG066 工具调用协议 v1（P6）— 控制键校验 / 剥离 / 重试覆盖折算。</summary>
public sealed class ToolCallProtocolTests {
    private static Dictionary<string, JsonElement> Args(string json) {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().ToDictionary(pair => pair.Name, pair => pair.Value.Clone(), StringComparer.Ordinal);
    }

    [Fact]
    public void Parse_WithoutControlKeys_IsOk_AndKeepsArguments() {
        var result = ToolCallProtocol.Parse(Args("""{"run_id":"123","tail":50}"""));

        result.IsOk.Should().BeTrue();
        result.Retry.IsDefault.Should().BeTrue();
        result.Arguments.Should().ContainKeys("run_id", "tail");
    }

    [Fact]
    public void Parse_RetryNone_StripsControlKey_AndDisablesRetry() {
        var result = ToolCallProtocol.Parse(Args("""{"run_id":"123","_retry":"none"}"""));

        result.IsOk.Should().BeTrue();
        result.Retry.Disabled.Should().BeTrue();
        result.Retry.EffectiveMaxAttempts.Should().Be(1);
        result.Arguments.Should().ContainKey("run_id");
        result.Arguments.Should().NotContainKey("_retry");
    }

    [Fact]
    public void Parse_RetryMaxAttempts_SetsOverride_AndStripsKey() {
        var result = ToolCallProtocol.Parse(Args("""{"_retry_max_attempts":5}"""));

        result.IsOk.Should().BeTrue();
        result.Retry.MaxAttempts.Should().Be(5);
        result.Retry.Disabled.Should().BeFalse();
        result.Arguments.Should().BeEmpty();
    }

    [Fact]
    public void Parse_RetryNone_WithLargerMax_NormalizesToDisabledOne() {
        var result = ToolCallProtocol.Parse(Args("""{"_retry":"none","_retry_max_attempts":5}"""));

        result.IsOk.Should().BeTrue();
        result.Retry.Disabled.Should().BeTrue();
        result.Retry.EffectiveMaxAttempts.Should().Be(1);
    }

    [Fact]
    public void Parse_UnknownControlKey_ReturnsUnknownFieldError_ListingSupportedKeys() {
        var result = ToolCallProtocol.Parse(Args("""{"_foo":"bar"}"""));

        result.IsOk.Should().BeFalse();
        result.Status.Should().Be(ToolCallProtocolStatus.UnknownControlKey);
        result.ErrorCode.Should().Be(ToolErrorCode.SchemaValidationUnknownField);
        result.ErrorMessage.Should().Contain("_retry").And.Contain("_retry_max_attempts");
        result.Arguments.Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"_retry":"sometimes"}""")]
    [InlineData("""{"_retry":true}""")]
    public void Parse_InvalidRetryValue_ReturnsFormatError(string json) {
        var result = ToolCallProtocol.Parse(Args(json));

        result.IsOk.Should().BeFalse();
        result.Status.Should().Be(ToolCallProtocolStatus.InvalidControlValue);
        result.ErrorCode.Should().Be(ToolErrorCode.SchemaValidationFormatError);
    }

    [Theory]
    [InlineData("""{"_retry_max_attempts":0}""")]
    [InlineData("""{"_retry_max_attempts":11}""")]
    [InlineData("""{"_retry_max_attempts":"5"}""")]
    public void Parse_InvalidRetryMaxAttempts_ReturnsOutOfRangeError(string json) {
        var result = ToolCallProtocol.Parse(Args(json));

        result.IsOk.Should().BeFalse();
        result.Status.Should().Be(ToolCallProtocolStatus.InvalidControlValue);
        result.ErrorCode.Should().Be(ToolErrorCode.SchemaValidationOutOfRange);
    }

    [Fact]
    public void Parse_UpperBoundAndAuto_AreAccepted() {
        var upper = ToolCallProtocol.Parse(Args("""{"_retry_max_attempts":10}"""));
        var auto = ToolCallProtocol.Parse(Args("""{"_retry":"auto"}"""));

        upper.IsOk.Should().BeTrue();
        upper.Retry.MaxAttempts.Should().Be(10);
        auto.IsOk.Should().BeTrue();
        auto.Retry.Disabled.Should().BeFalse();
    }

    [Fact]
    public void ControlKeysHint_MentionsBothKeysAndRange() {
        ToolCallProtocol.ControlKeysHint.Should().Contain("_retry").And.Contain("_retry_max_attempts").And.Contain("1~10");
    }
}

/// <summary>DSG066 P7 — 失败台账：记录、建议文案、成功清账、按 WaitKey 隔离。</summary>
public sealed class ToolRetryLedgerTests {
    [Fact]
    public void TransientFailure_ThenAdvice_ContainsCountAndError() {
        var ledger = new Tools.Handlers.ToolRetryLedger();
        ledger.RecordTransientFailure("gh_run_wait:o/r:1", "gh_run_wait", "EF005");
        ledger.RecordTransientFailure("gh_run_wait:o/r:1", "gh_run_wait", "EF006");

        Assert.True(ledger.TryGetAdvice("gh_run_wait:o/r:1", "gh_run_wait", out var advice));
        Assert.NotNull(advice);
        advice.RecentFailures.Should().Be(2);
        advice.RecentExhausted.Should().Be(0);
        advice.Text.Should().Contain("2 次瞬态失败").And.Contain("EF006").And.Contain("_retry=\"none\"");
    }

    [Fact]
    public void RetryExhausted_Advice_SuggestsHigherCap() {
        var ledger = new Tools.Handlers.ToolRetryLedger();
        ledger.RecordRetryExhausted("gh_run_wait:o/r:1", "gh_run_wait", 3, "HTTP 502");

        Assert.True(ledger.TryGetAdvice("gh_run_wait:o/r:1", "gh_run_wait", out var advice));
        Assert.NotNull(advice);
        advice.RecentExhausted.Should().Be(1);
        advice.LastAttempts.Should().Be(3);
        advice.Text.Should().Contain("耗尽重试 1 次").And.Contain("已尝试 3 次").And.Contain("_retry_max_attempts=5");
    }

    [Fact]
    public void RecordSuccess_ClearsLedger_AndMissReturnsFalse() {
        var ledger = new Tools.Handlers.ToolRetryLedger();
        ledger.RecordRetryExhausted("gh_run_wait:o/r:1", "gh_run_wait", 3, "HTTP 502");
        ledger.RecordSuccess("gh_run_wait:o/r:1", "gh_run_wait");

        ledger.TryGetAdvice("gh_run_wait:o/r:1", "gh_run_wait", out _).Should().BeFalse();
    }

    [Fact]
    public void NullWaitKey_FallsBackToToolName_AndIsolatesOtherTargets() {
        var ledger = new Tools.Handlers.ToolRetryLedger();
        ledger.RecordTransientFailure(null, "gh_run_wait", "EF005");

        ledger.TryGetAdvice(null, "gh_run_wait", out _).Should().BeTrue();
        ledger.TryGetAdvice("gh_run_wait:o/r:2", "gh_run_wait", out _).Should().BeFalse();
    }
}