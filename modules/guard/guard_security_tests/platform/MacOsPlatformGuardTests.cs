namespace Guard.Security.Tests;

/// <summary>
/// macOS 平台护栏测试 — 原始块设备、SIP 受保护目录、diskutil/csrutil 高危命令与例外放行。
/// </summary>
public class MacOsPlatformGuardTests {
    private readonly MacOsPlatformGuard _guard = new();

    [Theory]
    [InlineData("cat /dev/disk0")]
    [InlineData("dd if=/dev/rdisk2 of=out.img")]
    [InlineData("echo x > /dev/disk2")]
    [InlineData("diskutil eraseDisk APFS Backup /dev/disk4")]
    public void RawDiskDevice_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command, "/Users/me/project"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.RawDevice);
    }

    [Theory]
    [InlineData("rm -rf /System/Library")]
    [InlineData("sudo rm -rf /usr/bin")]
    [InlineData("rm -rf /")]
    [InlineData("rm -rf /*")]
    [InlineData("chmod -R 777 /")]
    [InlineData("echo x > /System/foo")]
    public void ProtectedSystemPath_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command, "/Users/me/project"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.ProtectedPath);
    }

    [Theory]
    [InlineData("cat /etc/hosts")]
    [InlineData("ls /System/Library")]
    [InlineData("rm -rf /usr/local/Cellar/foo")]
    [InlineData("rm -rf /tmp/build-cache")]
    [InlineData("echo x > /tmp/out.txt")]
    [InlineData("echo x > /dev/null")]
    [InlineData("rm -rf ./build")]
    [InlineData("echo x >nul")]
    public void SafeOrReadOnlyCommand_ShouldPass(string command) {
        _guard.Evaluate(new PlatformGuardContext(command, "/Users/me/project")).Should().BeNull();
    }

    [Theory]
    [InlineData("csrutil disable")]
    [InlineData("spctl --master-disable")]
    [InlineData("diskutil apfs deleteVolume /System/Volumes/Data")]
    [InlineData(":(){ :|:& };:")]
    [InlineData("rm -rf /tmp/x --no-preserve-root")]
    public void DangerousCommandPattern_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command, "/Users/me/project"));

        Assert.NotNull(finding);
        finding.Category.Should().BeOneOf(PlatformGuardCategory.DangerousCommand, PlatformGuardCategory.ProtectedPath);
    }

    [Fact]
    public void EvaluatePath_RawDiskOrSystem_ShouldReject() {
        _guard.EvaluatePath("/dev/disk0").Should().NotBeNull();
        _guard.EvaluatePath("/System/Library/CoreServices").Should().NotBeNull();
        _guard.EvaluatePath("/Users/me/project/notes.txt").Should().BeNull();
    }
}
