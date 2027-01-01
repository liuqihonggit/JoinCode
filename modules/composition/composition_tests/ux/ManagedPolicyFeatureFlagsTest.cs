namespace Composition.Tests.Commands;

/// <summary>
/// TASK407 企业托管设置开关族环境变量映射验证（总开关关闭时子开关不可用）。
/// </summary>
[Collection("command-output")]
public sealed class ManagedPolicyFeatureFlagsTest {
    [Fact]
    public void ManagedPolicyFlags_ReadEnvironmentOverrides() {
        var previous = (
            Environment.GetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS"),
            Environment.GetEnvironmentVariable("JCC_MANAGED_CUSTOM_HEADERS"),
            Environment.GetEnvironmentVariable("JCC_MANAGED_LOCKED_EFFORT"));
        try {
            Environment.SetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS", "0");
            Environment.SetEnvironmentVariable("JCC_MANAGED_CUSTOM_HEADERS", "1");
            Environment.SetEnvironmentVariable("JCC_MANAGED_LOCKED_EFFORT", "1");
            JccFeatureFlags.ManagedPolicySettingsEnabled.Should().BeFalse();
            JccFeatureFlags.ManagedCustomHeadersEnabled.Should().BeFalse("父开关关闭时子开关不可用");
            JccFeatureFlags.ManagedLockedEffortEnabled.Should().BeFalse("父开关关闭时子开关不可用");

            Environment.SetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS", "1");
            Environment.SetEnvironmentVariable("JCC_MANAGED_CUSTOM_HEADERS", "0");
            Environment.SetEnvironmentVariable("JCC_MANAGED_LOCKED_EFFORT", "1");
            JccFeatureFlags.ManagedPolicySettingsEnabled.Should().BeTrue();
            JccFeatureFlags.ManagedCustomHeadersEnabled.Should().BeFalse();
            JccFeatureFlags.ManagedLockedEffortEnabled.Should().BeTrue();
        } finally {
            Environment.SetEnvironmentVariable("JCC_MANAGED_POLICY_SETTINGS", previous.Item1);
            Environment.SetEnvironmentVariable("JCC_MANAGED_CUSTOM_HEADERS", previous.Item2);
            Environment.SetEnvironmentVariable("JCC_MANAGED_LOCKED_EFFORT", previous.Item3);
        }
    }
}
