namespace Hands.Shell.Tests;

/// <summary>PowerShell 删除直拦测试 — ADR 0214：任何版本、任何参数组合都不作为删除主通道。</summary>
public class PowerShellDeletionGuardTests {
    [Theory]
    [InlineData("Remove-Item ./work/a.txt", "pwsh.exe")]
    [InlineData("Remove-Item -LiteralPath ./work/a.txt", "pwsh.exe")]
    [InlineData("Remove-Item ./work/*", "pwsh.exe")]
    [InlineData("Remove-Item -Recurse -Include *.tmp ./work", "pwsh.exe")]
    [InlineData("rm ./work/a.txt", "powershell.exe")]
    [InlineData("ri ./work/a.txt", "pwsh.exe")]
    public void DeletionCommand_ShouldAlwaysBeBlocked(string command, string shellPath) {
        var rejection = Tools.Handlers.PowerShellDeletionGuard.Validate(command, shellPath);

        rejection.Should().NotBeNull();
        rejection.Should().Contain("PowerShell 删除被阻断");
        rejection.Should().Contain("delete_path");
    }

    [Theory]
    [InlineData("Get-ChildItem ./work", "pwsh.exe")]
    [InlineData("Write-Output ok", "pwsh.exe")]
    public void NonDeletionCommand_ShouldPass(string command, string shellPath) {
        Tools.Handlers.PowerShellDeletionGuard.Validate(command, shellPath).Should().BeNull();
    }

    [Fact]
    public void ScriptContainingDeletion_ShouldBeBlocked() {
        var rejection = Tools.Handlers.PowerShellDeletionGuard.ScanScript(
            "Remove-Item -Recurse ./work", "clean.ps1");

        rejection.Should().NotBeNull();
        rejection.Should().Contain("PowerShell 脚本被阻断");
    }

    [Fact]
    public void ScriptContainingRiAlias_ShouldBeBlocked() {
        var rejection = Tools.Handlers.PowerShellDeletionGuard.ScanScript(
            "ri ./work/a.txt", "clean.ps1");

        rejection.Should().NotBeNull("PowerShell 官方别名 ri 不能绕过脚本扫描");
    }

    [Fact]
    public void EncodedCommand_ShouldBeBlocked() {
        var rejection = Tools.Handlers.PowerShellDeletionGuard.Validate(
            "powershell -EncodedCommand ZQBiAA==", "pwsh.exe");

        rejection.Should().NotBeNull();
        rejection.Should().Contain("-EncodedCommand");
    }

    [Fact]
    public void FindScriptPath_ShouldReturnFileArgument() {
        Tools.Handlers.PowerShellDeletionGuard.FindScriptPath(
                "powershell -File \"./clean.ps1\" -NoProfile")
            .Should().Be("./clean.ps1");
    }
}