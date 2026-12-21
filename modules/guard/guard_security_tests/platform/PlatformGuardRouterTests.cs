namespace Guard.Security.Tests;

/// <summary>
/// 平台护栏路由表测试 — map[PlatformOs, IPlatformGuard] 覆盖完整、按平台选到正确子类、未登记值 fail-closed。
/// </summary>
public class PlatformGuardRouterTests {
    [Fact]
    public void Guards_ShouldCoverEveryPlatformOs() {
        var all = Enum.GetValues<PlatformOs>();
        PlatformGuardRouter.Guards.Should().HaveCount(all.Length);
        foreach (var os in all) {
            PlatformGuardRouter.Guards.Should().ContainKey(os);
            PlatformGuardRouter.For(os).Kind.Should().Be(os);
        }
    }

    [Fact]
    public void For_ShouldReturnPlatformSpecificSubclass() {
        PlatformGuardRouter.For(PlatformOs.Windows).Should().BeOfType<WindowsPlatformGuard>();
        PlatformGuardRouter.For(PlatformOs.MacOS).Should().BeOfType<MacOsPlatformGuard>();
        PlatformGuardRouter.For(PlatformOs.Linux).Should().BeOfType<LinuxPlatformGuard>();
    }

    [Fact]
    public void AllGuards_ShouldInheritPlatformGuardBase() {
        foreach (var guard in PlatformGuardRouter.Guards.Values) {
            guard.Should().BeAssignableTo<PlatformGuardBase>();
            guard.DisplayName.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void For_UnknownPlatform_ShouldFailClosed() {
        Action act = () => PlatformGuardRouter.For((PlatformOs)999);
        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少*");
    }

    [Fact]
    public void Current_ShouldMatchRunningOperatingSystem() {
        var expected = OperatingSystem.IsWindows() ? PlatformOs.Windows
            : OperatingSystem.IsMacOS() ? PlatformOs.MacOS
            : PlatformOs.Linux;
        PlatformGuardRouter.Current.Kind.Should().Be(expected);
        PlatformOsInfo.Current.Should().Be(expected);
    }

    [Fact]
    public void Evaluate_SameCommand_ShouldRouteByPlatform() {
        var findingWindows = PlatformGuardRouter.Evaluate(new PlatformGuardContext("echo x >nul"), PlatformOs.Windows);
        var findingLinux = PlatformGuardRouter.Evaluate(new PlatformGuardContext("echo x >nul"), PlatformOs.Linux);

        Assert.NotNull(findingWindows);
        findingWindows.Category.Should().Be(PlatformGuardCategory.ReservedDevice);
        findingLinux.Should().BeNull("nul 在 Linux 只是普通文件名，不应被 Windows 保留设备规则误拦");
    }
}
