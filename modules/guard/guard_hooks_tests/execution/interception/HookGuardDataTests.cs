namespace Guard.Tests.Hooks.Execution.Interception;

/// <summary>
/// <see cref="HookGuardData"/> 内嵌 yml 数据完整性 — VPN 进程名与重定向设备白名单必须由 yml 提供。
/// </summary>
public class HookGuardDataTests {
    [Fact]
    public void Default_Should_Load_Vpn_Process_Names() {
        HookGuardData.Default.VpnProcessNames.Should().BeEquivalentTo(
            ["vpn", "openvpn", "wireguard", "clash", "v2ray"]);
    }

    [Fact]
    public void Default_Should_Load_Safe_Redirect_Targets() {
        HookGuardData.Default.SafeRedirectTargets.Should().BeEquivalentTo(
            ["/dev/null", "/dev/stderr", "/dev/stdout"]);
    }

    [Fact]
    public void IsSafeDeviceTarget_Should_Use_Yml_Data() {
        RedirectWhitelistNode.IsSafeDeviceTarget("/dev/null").Should().BeTrue();
        RedirectWhitelistNode.IsSafeDeviceTarget("/dev/NULL").Should().BeTrue("匹配大小写不敏感");
        RedirectWhitelistNode.IsSafeDeviceTarget("nul").Should().BeFalse("nul 不在白名单，必须按工作区路径判定");
    }
}
