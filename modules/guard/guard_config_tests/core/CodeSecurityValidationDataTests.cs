namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="Core.Permission.CodeSecurityValidationData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class CodeSecurityValidationDataTests {
    private const string MinimalYaml = """
        dangerous_patterns:
          - "File.Delete"
        allowed_external_libs:
          - "System"
        shell_indicators:
          - "git "
        csharp_patterns:
          - "unsafe"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Permission.CodeSecurityValidationData.Default;
        data.DangerousPatterns.Should().HaveCount(27);
        data.DangerousPatterns.Should().Contain("Start");
        data.DangerousPatterns.Should().Contain("Socket.");
        data.AllowedExternalLibs.Should().HaveCount(11);
        data.AllowedExternalLibs.Should().Contain("System.Text.Json");
        data.AllowedExternalLibs.Should().Contain("Console");
        data.ShellIndicators.Should().HaveCount(28);
        data.ShellIndicators.Should().Contain("rm ");
        data.ShellIndicators.Should().Contain("Get-");
        data.CsharpPatterns.Should().HaveCount(11);
        data.CsharpPatterns.Should().Contain("var ");
        data.CsharpPatterns.Should().Contain("new ");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = Core.Permission.CodeSecurityValidationData.Parse(MinimalYaml, "test");
        data.DangerousPatterns.Should().Equal("File.Delete");
        data.AllowedExternalLibs.Should().Equal("System");
        data.ShellIndicators.Should().Equal("git ");
        data.CsharpPatterns.Should().Equal("unsafe");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Dangerous_Patterns() {
        var act = () => Core.Permission.CodeSecurityValidationData.Parse(
            "allowed_external_libs: ['System']\nshell_indicators: ['git ']\ncsharp_patterns: ['unsafe']", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*dangerous_patterns*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Shell_Indicators() {
        var act = () => Core.Permission.CodeSecurityValidationData.Parse(
            "dangerous_patterns: ['File.Delete']\nallowed_external_libs: ['System']\ncsharp_patterns: ['unsafe']", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*shell_indicators*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Entry() {
        const string yaml = """
            dangerous_patterns:
              - "File.Delete"
              - "file.delete"
            allowed_external_libs:
              - "System"
            shell_indicators:
              - "git "
            csharp_patterns:
              - "unsafe"
            """;

        var act = () => Core.Permission.CodeSecurityValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
