namespace Guard.Security.Tests;

/// <summary>
/// 平台护栏真机宿主测试 — 在真实操作系统运行时上验证路由选中本机护栏并拦截本机高危路径。
/// <para>
/// CI 的 <c>platform-guard-live</c> job 在 ubuntu-24.04 / macos-latest runner 上以
/// <c>FullyQualifiedName~PlatformGuard</c> 过滤运行本类与平台规则测试：
/// 路由 `Current` 选错护栏、本机规则漏拦、或安全路径被误伤，任一情况都会让 CI 变红。
/// </para>
/// </summary>
public class PlatformGuardLiveHostTests {
    /// <summary>测试用 CI 状态检查器 stub — 始终返回未运行，不拦截 git push。</summary>
    private sealed class NoOpCiStatusChecker : ICiRunStatusChecker {
        /// <inheritdoc />
        public ValueTask<CiRunStatus> CheckBranchCiStatusAsync(
            string workingDirectory, string? branch, CancellationToken ct)
            => ValueTask.FromResult(new CiRunStatus(false, branch ?? "", 0, null));
    }

    private static BashDefenseService CreateDefenseService() => new(
        new DangerousCommandNode(new CommandDangerClassifier()),
        new PlatformGuardNode(),
        new ArgvHashNode(),
        new RedirectWhitelistNode(),
        new StrictParseNode(),
        new GitPushCiGuardNode(new NoOpCiStatusChecker()));

    [Fact]
    public void RealUserHome_ShouldBeProtectedRoot_AndChildPathAllowed() {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.False(string.IsNullOrWhiteSpace(home), "宿主必须提供可用的用户主目录");
        var guard = PlatformGuardRouter.Current;

        var rootFinding = guard.EvaluatePath(home);

        Assert.NotNull(rootFinding);
        rootFinding.Category.Should().Be(PlatformGuardCategory.ProtectedPath);
        guard.EvaluatePath(Path.Combine(home, "jcc-platform-guard-probe", "notes.txt")).Should().BeNull();
    }

    [SkippableFact]
    public void LinuxHost_CurrentGuard_ShouldRouteToLinux_AndBlockLinuxHazards() {
        Skip.IfNot(OperatingSystem.IsLinux(), "仅在真实 Linux 主机运行");
        PlatformOsInfo.Current.Should().Be(PlatformOs.Linux);
        var guard = PlatformGuardRouter.Current;
        guard.Should().BeOfType<LinuxPlatformGuard>();

        RequireFinding(guard.Evaluate(new PlatformGuardContext("rm -rf /etc/JccProbeNeverExists", "/home/runner")),
            PlatformGuardCategory.ProtectedPath);
        RequireFinding(guard.Evaluate(new PlatformGuardContext("rm -rf /", "/home/runner")),
            PlatformGuardCategory.ProtectedPath);
        RequireFinding(guard.Evaluate(new PlatformGuardContext("dd if=/dev/zero of=/dev/sdz99", "/home/runner")),
            PlatformGuardCategory.RawDevice);
        RequireFinding(guard.Evaluate(new PlatformGuardContext("echo x > /proc/sysrq-trigger", "/home/runner")),
            PlatformGuardCategory.CriticalPath);
        RequireFinding(guard.Evaluate(new PlatformGuardContext(":(){ :|:& };:", "/home/runner")),
            PlatformGuardCategory.DangerousCommand);

        guard.Evaluate(new PlatformGuardContext("cat /etc/os-release", "/home/runner")).Should().BeNull();
        guard.Evaluate(new PlatformGuardContext("echo x > /dev/null", "/home/runner")).Should().BeNull();
        guard.Evaluate(new PlatformGuardContext("rm -rf /usr/local/Cellar/jcc-probe-never-exists", "/home/runner"))
            .Should().BeNull();
        guard.Evaluate(new PlatformGuardContext("echo x >nul", "/home/runner"))
            .Should().BeNull("Windows 保留设备名规则不应在 Linux 生效");
    }

    [SkippableFact]
    public void MacOsHost_CurrentGuard_ShouldRouteToMacOs_AndBlockMacOsHazards() {
        Skip.IfNot(OperatingSystem.IsMacOS(), "仅在真实 macOS 主机运行");
        PlatformOsInfo.Current.Should().Be(PlatformOs.MacOS);
        var guard = PlatformGuardRouter.Current;
        guard.Should().BeOfType<MacOsPlatformGuard>();

        RequireFinding(guard.Evaluate(new PlatformGuardContext("rm -rf /System/JccProbeNeverExists", "/Users/runner")),
            PlatformGuardCategory.ProtectedPath);
        RequireFinding(guard.Evaluate(new PlatformGuardContext("rm -rf /", "/Users/runner")),
            PlatformGuardCategory.ProtectedPath);
        RequireFinding(guard.Evaluate(new PlatformGuardContext("diskutil eraseDisk APFS Backup /dev/disk2", "/Users/runner")),
            PlatformGuardCategory.RawDevice);
        RequireFinding(guard.Evaluate(new PlatformGuardContext("csrutil disable", "/Users/runner")),
            PlatformGuardCategory.DangerousCommand);
        RequireFinding(guard.Evaluate(new PlatformGuardContext(":(){ :|:& };:", "/Users/runner")),
            PlatformGuardCategory.DangerousCommand);

        guard.Evaluate(new PlatformGuardContext("cat /etc/hosts", "/Users/runner")).Should().BeNull();
        guard.Evaluate(new PlatformGuardContext("echo x > /dev/null", "/Users/runner")).Should().BeNull();
        guard.Evaluate(new PlatformGuardContext("rm -rf /usr/local/Cellar/jcc-probe-never-exists", "/Users/runner"))
            .Should().BeNull();
        guard.Evaluate(new PlatformGuardContext("echo x >nul", "/Users/runner"))
            .Should().BeNull("Windows 保留设备名规则不应在 macOS 生效");
    }

    [SkippableFact]
    public void WindowsHost_CurrentGuard_ShouldRouteToWindows_AndBlockWindowsHazards() {
        Skip.IfNot(OperatingSystem.IsWindows(), "仅在真实 Windows 主机运行");
        PlatformOsInfo.Current.Should().Be(PlatformOs.Windows);
        var guard = PlatformGuardRouter.Current;
        guard.Should().BeOfType<WindowsPlatformGuard>();

        RequireFinding(guard.Evaluate(new PlatformGuardContext("echo x >nul.txt")),
            PlatformGuardCategory.ReservedDevice);
        RequireFinding(guard.Evaluate(new PlatformGuardContext(@"type \\.\JccProbeNoSuchDevice")),
            PlatformGuardCategory.RawDevice);
        var protectedTarget = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "JccProbeNeverExists.txt");
        RequireFinding(guard.Evaluate(new PlatformGuardContext($"del \"{protectedTarget}\"")),
            PlatformGuardCategory.ProtectedPath);

        guard.Evaluate(new PlatformGuardContext("echo hello")).Should().BeNull();
        guard.EvaluatePath(Path.Combine(Path.GetTempPath(), "jcc-platform-guard-live-ok.txt")).Should().BeNull();
    }

    [SkippableFact]
    public async Task HostDefenseChain_ShouldRejectHostHazard_AndAllowSafeEcho() {
        Skip.IfNot(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows(),
            "需要受支持的宿主操作系统");
        var service = CreateDefenseService();
        var workingDirectory = OperatingSystem.IsWindows() ? Path.GetTempPath() : "/tmp";
        var hazard = OperatingSystem.IsWindows() ? "echo x >nul.txt"
            : OperatingSystem.IsMacOS() ? "rm -rf /System/JccProbeNeverExists"
            : "rm -rf /etc/JccProbeNeverExists";

        var rejection = await service.ExecuteChainAsync(
            hazard, workingDirectory, SystemActuatorKind.Bash, GuardConfirmMode.None,
            null, null, CancellationToken.None);
        rejection.Should().NotBeNull("真实宿主应路由到本机平台护栏并在完整 BashDefense 链中拦截");

        var allowed = await service.ExecuteChainAsync(
            "echo hello", workingDirectory, SystemActuatorKind.Bash, GuardConfirmMode.None,
            null, null, CancellationToken.None);
        allowed.Should().BeNull("普通 echo 不应被平台护栏误拦");
    }

    private static void RequireFinding(PlatformGuardFinding? finding, PlatformGuardCategory expected) {
        Assert.NotNull(finding);
        finding.Category.Should().Be(expected);
    }
}
