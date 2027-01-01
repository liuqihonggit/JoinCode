namespace Composition.Tests.Commands;

/// <summary>
/// TASK407 斜杠命令参数补全开关族环境变量映射验证（总开关 + 回车按原文执行子开关；父开关关闭时子开关不可用）。
/// </summary>
[Collection("command-output")]
public sealed class SlashArgFeatureFlagsTest {
    [Fact]
    public void SlashArgumentFlags_ReadEnvironmentOverrides() {
        var previous = (
            Environment.GetEnvironmentVariable("JCC_SLASH_ARG_COMPLETION"),
            Environment.GetEnvironmentVariable("JCC_SLASH_ARG_ENTER_TYPED"));
        try {
            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_COMPLETION", "0");
            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_ENTER_TYPED", "1");
            JccFeatureFlags.SlashArgCompletionEnabled.Should().BeFalse();
            JccFeatureFlags.SlashArgEnterTypedEnabled.Should().BeFalse("父开关关闭时子开关不可用");

            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_COMPLETION", "1");
            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_ENTER_TYPED", "0");
            JccFeatureFlags.SlashArgCompletionEnabled.Should().BeTrue();
            JccFeatureFlags.SlashArgEnterTypedEnabled.Should().BeFalse();

            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_COMPLETION", "1");
            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_ENTER_TYPED", "1");
            JccFeatureFlags.SlashArgCompletionEnabled.Should().BeTrue();
            JccFeatureFlags.SlashArgEnterTypedEnabled.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_COMPLETION", previous.Item1);
            Environment.SetEnvironmentVariable("JCC_SLASH_ARG_ENTER_TYPED", previous.Item2);
        }
    }
}
