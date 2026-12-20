namespace Hands.Tests.Core;

public sealed class RetryPolicyTests {
    private const string ValidYaml = """
        schema_version: 1
        profiles:
          default:
            max_retry_count: 3
            initial_delay_ms: 1000
            max_delay_ms: 30000
            backoff_multiplier: 2.0
            enable_jitter: true
            jitter_factor: 0.1
          aggressive:
            max_retry_count: 5
            initial_delay_ms: 500
            max_delay_ms: 60000
            backoff_multiplier: 2.0
            enable_jitter: true
            jitter_factor: 0.2
          conservative:
            max_retry_count: 2
            initial_delay_ms: 2000
            max_delay_ms: 10000
            backoff_multiplier: 2.0
            enable_jitter: true
            jitter_factor: 0.05
        retryable_status_codes:
          - 408
          - 429
          - 500
          - 502
          - 503
          - 504
        retryable_exceptions:
          - HttpRequestException
          - TaskCanceledException
          - TimeoutException
          - IOException
        """;

    [Fact]
    public void RetryPolicyOptions_DefaultsComeFromYaml() {
        var options = RetryPolicyOptions.Default;

        options.MaxRetryCount.Should().Be(3);
        options.InitialDelay.Should().Be(TimeSpan.FromMilliseconds(1000));
        options.MaxDelay.Should().Be(TimeSpan.FromMilliseconds(30000));
        options.BackoffMultiplier.Should().Be(2.0);
        options.EnableJitter.Should().BeTrue();
        options.JitterFactor.Should().Be(0.1);
        options.RetryableStatusCodes.Should().BeEquivalentTo([408, 429, 500, 502, 503, 504]);
        options.RetryableExceptions.Should().BeEquivalentTo(
            [typeof(HttpRequestException), typeof(TaskCanceledException), typeof(TimeoutException), typeof(IOException)]);
    }

    [Fact]
    public void RetryPolicyOptions_ProfilesComeFromYaml() {
        var aggressive = RetryPolicyOptions.Aggressive;
        aggressive.MaxRetryCount.Should().Be(5);
        aggressive.InitialDelay.Should().Be(TimeSpan.FromMilliseconds(500));
        aggressive.MaxDelay.Should().Be(TimeSpan.FromMilliseconds(60000));
        aggressive.JitterFactor.Should().Be(0.2);

        var conservative = RetryPolicyOptions.Conservative;
        conservative.MaxRetryCount.Should().Be(2);
        conservative.InitialDelay.Should().Be(TimeSpan.FromMilliseconds(2000));
        conservative.MaxDelay.Should().Be(TimeSpan.FromMilliseconds(10000));
        conservative.JitterFactor.Should().Be(0.05);
    }

    [Fact]
    public void Parse_ValidYaml_ReadsProfilesCodesAndExceptions() {
        var data = RetryPolicyData.Parse(ValidYaml, "test");

        data.DefaultProfile.MaxRetryCount.Should().Be(3);
        data.AggressiveProfile.MaxRetryCount.Should().Be(5);
        data.ConservativeProfile.MaxRetryCount.Should().Be(2);
        data.RetryableStatusCodes.Should().BeEquivalentTo([408, 429, 500, 502, 503, 504]);
        data.RetryableExceptionTypes.Should().Contain(typeof(HttpRequestException));
    }

    [Theory]
    [InlineData("- NoSuchExceptionType", "retryable_exceptions", "未知异常类型")]
    [InlineData("", "retryable_exceptions", "缺少必填字段")]
    public void Parse_InvalidRetryableExceptions_FailFast(string replacement, string field, string expected) {
        var yaml = ValidYaml.Replace("""
            retryable_exceptions:
              - HttpRequestException
              - TaskCanceledException
              - TimeoutException
              - IOException
            """, replacement.Length == 0 ? string.Empty : $"{field}:\n  {replacement}");

        var act = () => RetryPolicyData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{expected}*");
    }

    [Theory]
    [InlineData("  - 999", "不是合法 HTTP 状态码")]
    [InlineData("  - 408\n  - 408", "重复")]
    [InlineData("  - abc", "不是合法 HTTP 状态码")]
    public void Parse_InvalidStatusCodes_FailFast(string firstLine, string expected) {
        var yaml = ValidYaml.Replace("""
            retryable_status_codes:
              - 408
              - 429
              - 500
              - 502
              - 503
              - 504
            """, $"retryable_status_codes:\n{firstLine}");

        var act = () => RetryPolicyData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{expected}*");
    }

    [Fact]
    public void Parse_UnknownTopLevelKey_FailFast() {
        var yaml = ValidYaml + "\nunexpected_key: 1\n";

        var act = () => RetryPolicyData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知字段*");
    }

    [Fact]
    public void Parse_MissingProfileField_FailFast() {
        var yaml = ValidYaml.Replace("    jitter_factor: 0.1", string.Empty, StringComparison.Ordinal);

        var act = () => RetryPolicyData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*jitter_factor*");
    }

    [Fact]
    public void Parse_InvalidJitterFactor_FailFast() {
        var yaml = ValidYaml.Replace("jitter_factor: 0.1", "jitter_factor: 1.5");

        var act = () => RetryPolicyData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*jitter_factor*");
    }

    [Fact]
    public async Task ExecuteAsync_CustomRetryableExceptionType_IsRetried() {
        var options = RetryPolicyOptions.Default with {
            MaxRetryCount = 1,
            InitialDelay = TimeSpan.Zero,
            MaxDelay = TimeSpan.Zero,
            EnableJitter = false,
            RetryableExceptions = new HashSet<Type> { typeof(CustomTransientException) }
        };
        await using var policy = new RetryPolicy(options);
        var attempts = 0;
        var retryNotified = 0;

        var result = await policy.ExecuteAsync(
            _ => {
                attempts++;
                if (attempts == 1) {
                    throw new CustomTransientException("transient");
                }
                return Task.FromResult(42);
            },
            onRetry: (_, _, _) => retryNotified++).ConfigureAwait(true);

        result.Should().Be(42);
        attempts.Should().Be(2);
        retryNotified.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteAsync_CustomPredicate_OverridesNonRetryableException() {
        var options = RetryPolicyOptions.Default with {
            MaxRetryCount = 1,
            InitialDelay = TimeSpan.Zero,
            MaxDelay = TimeSpan.Zero,
            EnableJitter = false
        };
        await using var policy = new RetryPolicy(options);
        var attempts = 0;

        var result = await policy.ExecuteAsync(
            _ => {
                attempts++;
                if (attempts == 1) {
                    throw new InvalidOperationException("custom retryable");
                }
                return Task.FromResult("ok");
            },
            isRetryable: ex => ex is InvalidOperationException).ConfigureAwait(true);

        result.Should().Be("ok");
        attempts.Should().Be(2);
    }

    [Fact]
    public async Task ExecuteAsync_RetryExhausted_ThrowsRetryExhaustedException() {
        var options = RetryPolicyOptions.Default with {
            MaxRetryCount = 2,
            InitialDelay = TimeSpan.Zero,
            MaxDelay = TimeSpan.Zero,
            EnableJitter = false
        };
        await using var policy = new RetryPolicy(options);
        var attempts = 0;

        var act = async () => await policy.ExecuteAsync<int>(
            _ => {
                attempts++;
                throw new HttpRequestException("boom");
            }).ConfigureAwait(true);

        await act.Should().ThrowAsync<RetryExhaustedException>().ConfigureAwait(true);
        attempts.Should().Be(3);
    }

    private sealed class CustomTransientException : Exception {
        public CustomTransientException(string message) : base(message) {
        }
    }
}