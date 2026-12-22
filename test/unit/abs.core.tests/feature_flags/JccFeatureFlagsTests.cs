namespace Abs.Tests.FeatureFlags;

/// <summary>
/// 跨层功能开关门面 — 默认值 / 真值 / 假值 / 非法值矩阵（ADR 0174、DSG055 §8.5）。
/// <para>环境变量是进程级的，同类测试串行执行；每个用例结束恢复原值。</para>
/// </summary>
[Collection("JccFeatureFlags-Env")]
[Trait("Category", "Deterministic")]
public sealed class JccFeatureFlagsTests {
    private const string DToTEnv = "JCC_DTOT";
    private const string DebugLogEnv = "JCC_DEBUGLOG";
    private const string DynamicRoutingEnv = "JCC_GITHUB_API_DYNAMIC_ROUTING";
    private const string LatencyRoutingEnv = "JCC_GITHUB_API_LATENCY_ROUTING";

    private static void WithEnv(string name, string? value, Action assertion) {
        var previous = Environment.GetEnvironmentVariable(name);
        try {
            Environment.SetEnvironmentVariable(name, value);
            assertion();
        } finally {
            Environment.SetEnvironmentVariable(name, previous);
        }
    }

    [Fact]
    public void DToT_Unset_DefaultEnabled() {
        WithEnv(DToTEnv, null, () => JccFeatureFlags.DToTEnabled.Should().BeTrue("未设置时默认启用"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("no")]
    [InlineData("off")]
    [InlineData(" FALSE ")]
    public void DToT_ExplicitFalsy_Disables(string raw) {
        WithEnv(DToTEnv, raw, () => JccFeatureFlags.DToTEnabled.Should().BeFalse());
    }

    [Theory]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("yes")]
    [InlineData("on")]
    [InlineData("garbage")]
    public void DToT_TruthyOrUnrecognized_StaysEnabled(string raw) {
        WithEnv(DToTEnv, raw, () => JccFeatureFlags.DToTEnabled.Should().BeTrue("非法值 fail-open，避免拼错误杀功能"));
    }

    [Fact]
    public void DebugLog_Unset_DefaultDisabled() {
        WithEnv(DebugLogEnv, null, () => JccFeatureFlags.DebugLogEnabled.Should().BeFalse());
    }

    [Theory]
    [InlineData("1")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    [InlineData("on")]
    public void DebugLog_Truthy_Enables(string raw) {
        WithEnv(DebugLogEnv, raw, () => JccFeatureFlags.DebugLogEnabled.Should().BeTrue());
    }

    [Fact]
    public void DebugLog_Zero_StaysDisabled() {
        WithEnv(DebugLogEnv, "0", () => JccFeatureFlags.DebugLogEnabled.Should().BeFalse());
    }

    [Fact]
    public void IsEnabled_UnknownFlag_Throws() {
        var act = () => JccFeatureFlags.IsEnabled((JccFeatureFlag)999);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void UpdateCheck_Unset_DefaultEnabled() {
        WithEnv("JCC_UPDATE_CHECK", null, () => JccFeatureFlags.UpdateCheckEnabled.Should().BeTrue());
    }

    [Fact]
    public void UpdateCheck_Zero_Disables() {
        WithEnv("JCC_UPDATE_CHECK", "0", () => JccFeatureFlags.UpdateCheckEnabled.Should().BeFalse());
    }

    [Fact]
    public void ChildFlag_ParentDisabled_ForcesDisabled() {
        WithEnv(DynamicRoutingEnv, "0", () => WithEnv(LatencyRoutingEnv, "1", () =>
            JccFeatureFlags.GitHubApiLatencyRoutingEnabled.Should().BeFalse("父级总开关关闭时子开关不得生效")));
    }

    [Fact]
    public void ChildFlag_ParentEnabled_UsesOwnValue() {
        WithEnv(DynamicRoutingEnv, "1", () => WithEnv(LatencyRoutingEnv, "0", () =>
            JccFeatureFlags.GitHubApiLatencyRoutingEnabled.Should().BeFalse("父级开启时子开关由自身决定")));
        WithEnv(DynamicRoutingEnv, "1", () => WithEnv(LatencyRoutingEnv, "1", () =>
            JccFeatureFlags.GitHubApiLatencyRoutingEnabled.Should().BeTrue()));
    }
}
