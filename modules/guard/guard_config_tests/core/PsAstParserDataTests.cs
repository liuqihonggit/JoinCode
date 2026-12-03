namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="JoinCode.Guard.Security.PowerShell.PsAstParserData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PsAstParserDataTests {
    private const string MinimalYaml = """
        transient_error_ids: ["PwshError"]
        ps_executable_names: ["pwsh"]
        alt_param_prefixes: ["/"]
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Guard.Security.PowerShell.PsAstParserData.Default;
        data.TransientErrorIds.Should().HaveCount(8);
        data.TransientErrorIds.Should().Contain("ParseException");
        data.PsExecutableNames.Should().BeEquivalentTo(["pwsh", "pwsh.exe", "powershell", "powershell.exe"]);
        data.AltParamPrefixes.Should().BeEquivalentTo(['/', '\u2013', '\u2014', '\u2015']);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = JoinCode.Guard.Security.PowerShell.PsAstParserData.Parse(MinimalYaml, "test");
        data.TransientErrorIds.Should().Equal("PwshError");
        data.PsExecutableNames.Should().Equal("pwsh");
        data.AltParamPrefixes.Should().Equal('/');
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        var act = () => JoinCode.Guard.Security.PowerShell.PsAstParserData.Parse(
            "ps_executable_names: ['pwsh']\nalt_param_prefixes: ['/']", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*transient_error_ids*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Multi_Char_Prefix() {
        const string yaml = """
            transient_error_ids: ["PwshError"]
            ps_executable_names: ["pwsh"]
            alt_param_prefixes: ["//"]
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsAstParserData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*单个字符*");
    }
}
