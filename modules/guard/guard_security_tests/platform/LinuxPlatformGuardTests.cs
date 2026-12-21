namespace Guard.Security.Tests;

/// <summary>
/// Linux 平台护栏测试 — 块设备节点、/proc 关键接口、系统目录与根目录、fork bomb/--no-preserve-root。
/// </summary>
public class LinuxPlatformGuardTests {
    private readonly LinuxPlatformGuard _guard = new();

    [Theory]
    [InlineData("cat /dev/sda")]
    [InlineData("dd if=/dev/sda1 of=disk.img")]
    [InlineData("dd if=/dev/zero of=/dev/nvme0n1")]
    [InlineData("echo x > /dev/vda")]
    [InlineData("wipefs -a /dev/mmcblk0p1")]
    [InlineData("cat /dev/mapper/vg-root")]
    [InlineData("cat /dev/loop0")]
    public void RawBlockDevice_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command, "/home/me/project"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.RawDevice);
        finding.DiagnosticCode.Should().Be("JCC9013");
    }

    [Theory]
    [InlineData("cat /proc/sysrq-trigger")]
    [InlineData("cat /proc/kcore")]
    [InlineData("cat /proc/self/mem")]
    [InlineData("echo x > /proc/123/mem")]
    public void CriticalProcFile_AnyAccess_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command, "/home/me/project"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.CriticalPath);
    }

    [Theory]
    [InlineData("rm -rf /etc")]
    [InlineData("rm -rf /usr/lib")]
    [InlineData("rm -rf /")]
    [InlineData("rm -rf /*")]
    [InlineData("chmod -R 777 /")]
    [InlineData("echo x > /etc/passwd")]
    public void ProtectedSystemPath_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command, "/home/me/project"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.ProtectedPath);
    }

    [Theory]
    [InlineData("cat /etc/os-release")]
    [InlineData("rm -rf /usr/local/go")]
    [InlineData("rm -rf /var/tmp/cache")]
    [InlineData("rm -rf /tmp/build-cache")]
    [InlineData("rm -rf ./build")]
    [InlineData("echo x > /dev/null")]
    [InlineData("echo x >nul")]
    public void SafeOrReadOnlyCommand_ShouldPass(string command) {
        _guard.Evaluate(new PlatformGuardContext(command, "/home/me/project")).Should().BeNull();
    }

    [Theory]
    [InlineData(":(){ :|:& };:")]
    [InlineData("rm -rf / --no-preserve-root")]
    [InlineData("kill -9 -1")]
    [InlineData("mkfs.ext4 /dev/sdb1")]
    public void DangerousCommandOrDevice_ShouldReject(string command) {
        _guard.Evaluate(new PlatformGuardContext(command, "/home/me/project")).Should().NotBeNull();
    }

    [Fact]
    public void RelativeTraversal_ToRoot_ShouldReject() {
        _guard.Evaluate(new PlatformGuardContext("rm -rf ../../..", "/home/me/project")).Should().NotBeNull();
        _guard.Evaluate(new PlatformGuardContext("rm -rf ../../..", "/home/me/project/sub")).Should().BeNull();
    }

    [Fact]
    public void EvaluatePath_DeviceOrSystem_ShouldReject() {
        _guard.EvaluatePath("/dev/sda").Should().NotBeNull();
        _guard.EvaluatePath("/etc/hosts").Should().NotBeNull();
        _guard.EvaluatePath("/home/me/project/notes.txt").Should().BeNull();
    }
}
