namespace Abs.Tests.Security;

/// <summary>
/// <see cref="ShellDetectionData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public sealed class ShellDetectionDataTests {
    private const string MinimalYaml = """
        powershell_indicators:
          - "pwsh"
        bash_indicators:
          - "#!/bin/bash"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = ShellDetectionData.Default;
        data.PowerShellIndicators.Should().HaveCount(12);
        data.PowerShellIndicators.Should().Contain(["powershell", "ForEach-Object"]);
        data.BashIndicators.Should().HaveCount(8);
        data.BashIndicators.Should().Contain(["bash", "#!/bin/bash", "sed "]);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = ShellDetectionData.Parse(MinimalYaml, "test");
        data.PowerShellIndicators.Should().Equal("pwsh");
        data.BashIndicators.Should().Equal("#!/bin/bash");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Bash_Indicators() {
        var act = () => ShellDetectionData.Parse("powershell_indicators: [\"pwsh\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*bash_indicators*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Entry() {
        var act = () => ShellDetectionData.Parse(
            "powershell_indicators: [\"pwsh\", \"PWSH\"]\nbash_indicators: [\"bash\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
