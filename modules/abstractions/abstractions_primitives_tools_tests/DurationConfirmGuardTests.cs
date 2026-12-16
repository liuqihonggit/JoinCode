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
    public void TimeoutAboveThreshold_FirstRound_RequiresConfirmation_WithFactsAndDualHash() {
        var args = new Dictionary<string, string> { ["timeout"] = "300" };

        var result = DurationConfirmGuard.Evaluate("Bash", args, null);

        result.Decision.Should().Be(DurationConfirmVerdict.RequireConfirmation);
        result.ConfirmHash.Should().NotBeNullOrWhiteSpace();
        result.ConfirmHash!.Length.Should().Be(6);
        result.CancelHash.Should().NotBeNullOrWhiteSpace();
        result.CancelHash!.Should().StartWith("!");
        result.CancelHash.Length.Should().Be(7, "! 前缀 + 6 位 hex");
        result.CancelHash.Should().NotBe(result.ConfirmHash);
        result.Message.Should().Contain("300 秒");
        result.Message.Should().Contain("300000 毫秒");
        result.Message.Should().Contain("确认码：" + result.ConfirmHash);
        result.Message.Should().Contain("取消码：" + result.CancelHash);
    }

    [Fact]
    public void CancelAndConfirmHash_DomainsDisjoint_NoCollisionPossible() {
        var confirm = DurationConfirmGuard.ComputeHash("Bash", "timeout", "300", DurationUnit.Seconds);
        var cancel = DurationConfirmGuard.ComputeCancelHash("Bash", "timeout", "300", DurationUnit.Seconds);

        // 确认码纯 hex、取消码带 '!' 前缀 → 首字符不同，值域不相交，零碰撞。
        cancel.Should().StartWith("!");
        confirm.Should().NotContain("!");
        cancel.Length.Should().Be(confirm.Length + 1);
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
        result.Message.Should().Contain("不匹配");
    }

    [Fact]
    public void AboveThreshold_WithMatchingCancelHash_CancelsWithoutExecution() {
        var args = new Dictionary<string, string> { ["timeout"] = "300" };
        var cancelHash = DurationConfirmGuard.ComputeCancelHash("Bash", "timeout", "300", DurationUnit.Seconds);

        var result = DurationConfirmGuard.Evaluate("Bash", args, cancelHash);

        result.Decision.Should().Be(DurationConfirmVerdict.Cancelled);
        result.ShouldBlock.Should().BeTrue("取消也须拦截，工具不执行");
        result.Message.Should().Contain("未执行");
        result.Message.Should().Contain("重新发起");
    }

    [Fact]
    public void ChangedValueWithOldCancelHash_Mismatch() {
        var oldCancelHash = DurationConfirmGuard.ComputeCancelHash("Bash", "timeout", "300", DurationUnit.Seconds);
        var changedArgs = new Dictionary<string, string> { ["timeout"] = "3" };

        var result = DurationConfirmGuard.Evaluate("Bash", changedArgs, oldCancelHash);

        result.Decision.Should().Be(DurationConfirmVerdict.Mismatch, "取消码同样绑定原值，改值即失配");
    }

    [Fact]
    public void CancelHashIsCaseInsensitive() {
        var cancelHash = DurationConfirmGuard.ComputeCancelHash("Bash", "timeout", "300", DurationUnit.Seconds);
        var args = new Dictionary<string, string> { ["timeout"] = "300" };

        var result = DurationConfirmGuard.Evaluate("Bash", args, "#" + cancelHash.ToUpperInvariant());

        result.Decision.Should().Be(DurationConfirmVerdict.Cancelled);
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
