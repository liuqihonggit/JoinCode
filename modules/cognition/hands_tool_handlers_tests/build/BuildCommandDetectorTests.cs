// 识别器的输入是命令文本而不是要访问的文件路径：这里必须覆盖 Windows 盘符/C 盘反斜杠写法（pwsh -c "cd D:\...; dotnet build"），
// 才不会在 Linux CI 上因为"文件路径语义分叉"把真实存在的写法漏掉。故豁免 JCC1018。
#pragma warning disable JCC1018
namespace Hands.Tests.Build;

/// <summary>
/// 编译命令识别测试（DSG059）— 包装器展开、分段、变量前缀、脚本，以及"字符串内容不算命令"的反例。
/// 真机取证：这些写法原先全部绕过编译队列，两个全量编译并发会互相清 obj（CS0006）。
/// </summary>
public sealed class BuildCommandDetectorTests {
    [Theory]
    [InlineData("dotnet build modules/mcp/mcp/mcp.csproj")]
    [InlineData("dotnet test JoinCode.slnx --no-build")]
    [InlineData("dotnet publish -c Release")]
    [InlineData("msbuild JoinCode.slnx")]
    [InlineData("pwsh -NoProfile -Command \"dotnet build modules/mcp/mcp/mcp.csproj\"")]
    [InlineData("powershell -Command \"dotnet build x.csproj\"")]
    [InlineData("cmd /c \"dotnet build x.csproj\"")]
    [InlineData("bash -c \"dotnet test x.csproj\"")]
    [InlineData("cd D:\\project\\w1 && dotnet build x.csproj")]
    [InlineData("$env:JCC_DTOT=0; dotnet build x.csproj")]
    [InlineData("& \"C:\\Program Files\\dotnet\\dotnet.exe\" build x.csproj")]
    [InlineData("pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1")]
    [InlineData("./non_deliverables_tools/scripts/Build-AllDomains.ps1")]
    public void TryMatch_RecognizesBuildThroughWrappersAndPrefixes(string command) {
        BuildCommandDetector.TryMatch(command, out var coreCommand).Should().BeTrue();
        coreCommand.Should().NotBeNullOrWhiteSpace("队列执行的是归一化命令，不能是空串");
    }

    [Theory]
    [InlineData("dotnet format JoinCode.slnx")]
    [InlineData("dotnet run --project modules/apps/cli")]
    [InlineData("dotnet restore JoinCode.slnx")]
    [InlineData("echo dotnet build x.csproj")]
    [InlineData("Write-Output \"dotnet build x.csproj\"")]
    [InlineData("Get-ChildItem -Recurse")]
    [InlineData("powershell -NoProfile -Command \"Start-Sleep -Seconds 90\"")]
    [InlineData("pwsh -Command \"Get-Content build.ps1\"")]
    [InlineData("")]
    [InlineData("   ")]
    public void TryMatch_LeavesNonBuildCommandsAlone(string command) {
        BuildCommandDetector.TryMatch(command, out var coreCommand).Should().BeFalse();
        coreCommand.Should().BeEmpty();
    }

    [Fact]
    public void TryMatch_NormalizesWrapperToInnerCommand() {
        BuildCommandDetector.TryMatch(
            "pwsh -NoProfile -Command \"dotnet build modules/mcp/mcp/mcp.csproj\"", out var coreCommand)
            .Should().BeTrue();

        coreCommand.Should().Be("dotnet build modules/mcp/mcp/mcp.csproj",
            "队列入队的必须是 dotnet 本体，多一层 pwsh 包装就多一层进程与转义风险");
    }

    [Fact]
    public void TryMatch_KeepsScriptCommandForBuildScript() {
        BuildCommandDetector.TryMatch(
            "pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1", out var coreCommand)
            .Should().BeTrue();

        coreCommand.Should().Contain("Build-AllDomains.ps1",
            "脚本本身就是编译入口，队列执行它而不是展开脚本内容");
    }

    [Fact]
    public void TryMatch_DoesNotTreatQuotedTextAsCommand() {
        BuildCommandDetector.TryMatch("Write-Output \"dotnet build x.csproj; dotnet test y.csproj\"", out _)
            .Should().BeFalse("引号里是字符串内容，不是两条命令");
    }
}
