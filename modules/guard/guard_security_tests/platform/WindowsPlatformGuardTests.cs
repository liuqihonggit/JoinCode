// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace Guard.Security.Tests;

/// <summary>
/// Windows 平台护栏测试 — 保留设备名变体、设备命名空间、盘符根/系统目录、ADS/尾点/盘符相对路径。
/// </summary>
public class WindowsPlatformGuardTests {
    private readonly WindowsPlatformGuard _guard = new();

    [Theory]
    [InlineData("echo x >nul", "nul")]
    [InlineData("echo x 2>nul", "nul")]
    [InlineData("echo x >> NUL", "nul")]
    [InlineData("echo x > nul.txt", "nul")]
    [InlineData("echo x > nul:", "nul")]
    [InlineData("echo x > nul.", "nul")]
    [InlineData("echo x > con", "con")]
    [InlineData("echo x > prn", "prn")]
    [InlineData("echo x > aux", "aux")]
    [InlineData("echo x > com1", "com1")]
    [InlineData("echo x > lpt9", "lpt9")]
    [InlineData("echo x > com¹", "com¹")]
    [InlineData("echo x > lpt³", "lpt³")]
    [InlineData("echo x > CONOUT$", "conout$")]
    [InlineData("echo x > CONIN$", "conin$")]
    [InlineData("echo x > dir/con", "con")]
    [InlineData("echo x > \"nul\"", "nul")]
    [InlineData("cmd /c \"echo hi > nul\"", "nul")]
    public void ReservedDevice_InRedirect_ShouldReject(string command, string expectedDevice) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.ReservedDevice);
        finding.DiagnosticCode.Should().Be("JCC9005");
        finding.Message.Should().Contain(expectedDevice);
    }

    [Fact]
    public void ReservedDevice_LegacyMessage_ShouldGuideAndMentionMtp() {
        var finding = _guard.Evaluate(new PlatformGuardContext("echo x >nul"));

        Assert.NotNull(finding);
        finding.Message.Should().Contain("/dev/null");
        finding.Message.Should().Contain(">NUL");
        finding.Message.Should().Contain(">nul.");
        finding.Message.Should().Contain(">con");
        finding.Message.Should().Contain("MTP");
    }

    [Theory]
    [InlineData("echo hello")]
    [InlineData("touch nul")]
    [InlineData("echo x > /dev/null")]
    [InlineData("echo x > output.txt")]
    public void ReservedDevice_NonRedirect_ShouldPass(string command) {
        _guard.Evaluate(new PlatformGuardContext(command)).Should().BeNull();
    }

    [Theory]
    [InlineData(@"type \\.\PhysicalDrive0")]
    [InlineData(@"echo x > \\.\PhysicalDrive0")]
    [InlineData(@"dd if=\\.\PhysicalDrive0")]
    [InlineData(@"echo x > \\?\GLOBALROOT\Device\Harddisk0\Partition0")]
    [InlineData(@"copy a \Device\Harddisk0\DR0")]
    [InlineData(@"echo x > \??\PhysicalDrive0")]
    [InlineData(@"echo x > //./PhysicalDrive0")]
    public void DeviceNamespace_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.RawDevice);
        finding.DiagnosticCode.Should().Be("JCC9013");
    }

    [Theory]
    [InlineData(@"rm -rf C:\Windows")]
    [InlineData(@"del C:\Windows\JccProbeNeverExists.txt")]
    [InlineData(@"Remove-Item -Recurse -Force ""C:/Program Files/JccProbe""")]
    [InlineData(@"rm -rf D:\")]
    [InlineData(@"del D:\*")]
    [InlineData(@"del %SystemRoot%\System32\JccProbeNeverExists")]
    [InlineData(@"powershell -Command ""Remove-Item -Recurse -Force C:\Windows\Temp\JccProbe""")]
    [InlineData(@"cmd /c ""rmdir /s /q C:\Windows""")]
    public void ProtectedSystemPath_Mutation_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command, @"D:\project\w3"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.ProtectedPath);
    }

    [Theory]
    [InlineData(@"cat C:\Windows\win.ini")]
    [InlineData(@"dir C:\Windows")]
    [InlineData(@"rg TODO C:\Windows")]
    public void ProtectedSystemPath_ReadOnly_ShouldPass(string command) {
        _guard.Evaluate(new PlatformGuardContext(command, @"D:\project\w3")).Should().BeNull();
    }

    [Fact]
    public void NormalWorkspaceMutation_ShouldPass() {
        _guard.Evaluate(new PlatformGuardContext(@"rm -rf D:\project\w3\.xxx\build", @"D:\project\w3"))
            .Should().BeNull();
    }

    [Theory]
    [InlineData(@"cat C:\Windows\System32\config\SAM")]
    [InlineData(@"del %SystemRoot%\System32\config\SYSTEM")]
    public void CriticalSystemFile_AnyAccess_ShouldReject(string command) {
        var finding = _guard.Evaluate(new PlatformGuardContext(command));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.CriticalPath);
    }

    [Fact]
    public void RedirectWrite_ToProtectedPath_ShouldReject() {
        var finding = _guard.Evaluate(new PlatformGuardContext(@"echo x > C:\Windows\JccProbeNeverExists.txt"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.ProtectedPath);
        finding.RuleId.Should().Be("protected-path-write");
    }

    [Fact]
    public void RedirectWrite_ToDriveRoot_ShouldReject() {
        var finding = _guard.Evaluate(new PlatformGuardContext(@"echo x > D:\"));

        Assert.NotNull(finding);
        finding.Category.Should().Be(PlatformGuardCategory.ProtectedPath);
        finding.RuleId.Should().Be("protected-root-write");
    }

    [Fact]
    public void TrailingDotBypass_OnProtectedPath_ShouldReject() {
        _guard.Evaluate(new PlatformGuardContext(@"rm -rf C:\Windows.\System32")).Should().NotBeNull();
    }

    [Fact]
    public void AlternateDataStream_OnRedirect_ShouldReject() {
        var finding = _guard.Evaluate(new PlatformGuardContext(
            "echo x > .xxx\\out.txt:hidden", @"D:\project\w3"));

        Assert.NotNull(finding);
        finding.RuleId.Should().Be("windows-ads");
    }

    [Fact]
    public void DriveRelativePath_OnMutation_ShouldReject() {
        var finding = _guard.Evaluate(new PlatformGuardContext(@"del D:jcc_probe.txt", @"D:\project\w3"));

        Assert.NotNull(finding);
        finding.RuleId.Should().Be("windows-drive-relative");
    }

    [Fact]
    public void TrailingDotSegment_OnRedirect_ShouldReject() {
        var finding = _guard.Evaluate(new PlatformGuardContext("echo x > .xxx\\out.", @"D:\project\w3"));

        Assert.NotNull(finding);
        finding.RuleId.Should().Be("windows-trailing-dot-space");
    }

    [Theory]
    [InlineData("nul", "JCC9005")]
    [InlineData("nul.txt", "JCC9005")]
    [InlineData(@"\\.\PhysicalDrive0", "JCC9013")]
    [InlineData(@"C:\Windows\System32\drivers\etc\hosts", "JCC9013")]
    [InlineData("C:\\", "JCC9013")]
    public void EvaluatePath_DangerousTarget_ShouldReject(string path, string expectedCode) {
        var finding = _guard.EvaluatePath(path);

        Assert.NotNull(finding);
        finding.DiagnosticCode.Should().Be(expectedCode);
    }

    [Fact]
    public void EvaluatePath_NormalFile_ShouldPass() {
        _guard.EvaluatePath(@"D:\project\w3\notes.txt").Should().BeNull();
    }
}
