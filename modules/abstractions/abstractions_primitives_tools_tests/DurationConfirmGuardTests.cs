namespace CliNodes.Tests;

/// <summary>
/// 时长参数单位防错门卫（ADR 0216）核心规则测试 — 只守关键点：
/// 阈值判定、二阶段确认、参数漂移、单位换算、fail-closed、开关。
/// <para>环境变量是进程全局，本类用 collection 禁用并行避免相互污染。</para>
/// </summary>
[Collection(DurationConfirmGuardTests.CollectionName)]
public sealed class DurationConfirmGuardTests {
    public const string CollectionName = "DurationConfirmGuard.Serial";

    private const string SwitchEnv = "JCC_DURATION_CONFIRM";
    private const string ThresholdEnv = "JCC_PARAM_DURATION_CONFIRM_GUARD_CONFIRM_ABOVE_SECONDS";

    public DurationConfirmGuardTests() {
        Environment.SetEnvironmentVariable(SwitchEnv, "1");
        Environment.SetEnvironmentVariable(ThresholdEnv, "120");
    }

    [Fact]
    public void TimeoutWithinThreshold_Passes() {
        var args = new Dictionary<string, string> { ["timeout"] = "60" };

        var result = DurationConfirmGuard.Evaluate("Bash", args, null);

        result.Decision.Should().Be(DurationConfirmVerdict.Pass);
        result.ShouldBlock.Should().BeFalse();
    }

    [Fact]
    public void TimeoutAboveThreshold_FirstRound_RequiresConfirmation_WithFactsAndHash() {
        var args = new Dictionary<string, string> { ["timeout"] = "300" };

        var result = DurationConfirmGuard.Evaluate("Bash", args, null);

        result.Decision.Should().Be(DurationConfirmVerdict.RequireConfirmation);
        result.ConfirmHash.Should().NotBeNullOrWhiteSpace();
        result.ConfirmHash!.Length.Should().Be(6);
        result.Message.Should().Contain("300 秒");
        result.Message.Should().Contain("300000 毫秒");
        result.Message.Should().Contain("#" + result.ConfirmHash);
    }

    [Fact]
    public void AboveThreshold_WithMatchingHash_Passes() {
        var args = new Dictionary<string, string> { ["timeout"] = "300" };
        var hash = DurationConfirmGuard.ComputeHash("Bash", "timeout", "300", DurationUnit.Seconds);

        var result = DurationConfirmGuard.Evaluate("Bash", args, hash);

        result.Decision.Should().Be(DurationConfirmVerdict.Pass);
    }

    [Fact]
    public void AboveThreshold_ChangedValueWithOldHash_Mismatch() {
        var oldHash = DurationConfirmGuard.ComputeHash("Bash", "timeout", "300", DurationUnit.Seconds);
        var changedArgs = new Dictionary<string, string> { ["timeout"] = "3" }; // 想改成 3 秒却沿用 300 的码

        var result = DurationConfirmGuard.Evaluate("Bash", changedArgs, oldHash);

        result.Decision.Should().Be(DurationConfirmVerdict.Mismatch);
        result.Message.Should().Contain("确认码不匹配");
    }

    [Fact]
    public void SwitchOff_PassesEvenAboveThreshold() {
        Environment.SetEnvironmentVariable(SwitchEnv, "0");
        var args = new Dictionary<string, string> { ["timeout"] = "99999" };

        var result = DurationConfirmGuard.Evaluate("Bash", args, null);

        result.Decision.Should().Be(DurationConfirmVerdict.Pass);
    }

    [Fact]
    public void MillisecondUnit_ConvertsCorrectly() {
        // 直接验证 hash 单位参与规范串：同值不同单位产生不同确认码。
        var secondsHash = DurationConfirmGuard.ComputeHash("sleep", "duration", "120", DurationUnit.Seconds);
        var millisHash = DurationConfirmGuard.ComputeHash("sleep", "duration", "120", DurationUnit.Milliseconds);

        secondsHash.Should().NotBe(millisHash);
    }

    [Fact]
    public void UnparsableValue_FailClosed_RequiresConfirmation() {
        var args = new Dictionary<string, string> { ["timeout"] = "not-a-number" };

        var result = DurationConfirmGuard.Evaluate("Bash", args, null);

        result.Decision.Should().Be(DurationConfirmVerdict.RequireConfirmation);
        result.Message.Should().Contain("无法解析");
    }

    [Fact]
    public void UnregisteredTool_Passes() {
        var args = new Dictionary<string, string> { ["timeout"] = "9999" };

        var result = DurationConfirmGuard.Evaluate("UnknownTool", args, null);

        result.Decision.Should().Be(DurationConfirmVerdict.Pass);
    }

    [Fact]
    public void ConfirmHashIsCaseInsensitive() {
        var hash = DurationConfirmGuard.ComputeHash("Bash", "timeout", "300", DurationUnit.Seconds);
        var args = new Dictionary<string, string> { ["timeout"] = "300" };

        var result = DurationConfirmGuard.Evaluate("Bash", args, "#" + hash.ToUpperInvariant());

        result.Decision.Should().Be(DurationConfirmVerdict.Pass);
    }
}

[CollectionDefinition(DurationConfirmGuardTests.CollectionName, DisableParallelization = true)]
public sealed class DurationConfirmGuardCollection;
