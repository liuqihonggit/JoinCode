namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="PsReadOnlyValidationData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PsReadOnlyValidationDataTests {
    private const string MinimalYaml = """
        safe_output_cmdlets:
          - "out-null"
        cwd_changing_cmdlets:
          - "set-location"
        common_parameters:
          - "-erroraction"
        cmdlets:
          "get-childitem":
            safe_flags: ["-path", "-recurse"]
          "convertto-json":
            allow_all_flags: true
            check_arg_leaks: true
          "hostname":
            safe_flags: []
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Guard.Security.PowerShell.PsReadOnlyValidationData.Default;
        data.SafeOutputCmdlets.Should().Contain("out-null");
        data.CwdChangingCmdlets.Should().Contain("new-psdrive");
        data.CommonParameters.Should().Contain("-erroraction");

        data.Cmdlets["get-childitem"].SafeFlags.Should().Contain("-recurse");
        data.Cmdlets["get-childitem"].AllowAllFlags.Should().BeFalse();
        data.Cmdlets["convertto-json"].AllowAllFlags.Should().BeTrue();
        data.Cmdlets["convertto-json"].CheckArgLeaks.Should().BeTrue();
        data.Cmdlets["hostname"].SafeFlags.Should().BeEmpty();
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = JoinCode.Guard.Security.PowerShell.PsReadOnlyValidationData.Parse(MinimalYaml, "test");
        data.Cmdlets.Should().HaveCount(3);
        data.Cmdlets["convertto-json"].AllowAllFlags.Should().BeTrue();
        data.Cmdlets["get-childitem"].SafeFlags.Should().BeEquivalentTo(["-path", "-recurse"]);
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Cmdlets() {
        const string yaml = """
            safe_output_cmdlets:
              - "out-null"
            cwd_changing_cmdlets:
              - "set-location"
            common_parameters:
              - "-erroraction"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsReadOnlyValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*cmdlets*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Unknown_Field() {
        const string yaml = """
            safe_output_cmdlets:
              - "out-null"
            cwd_changing_cmdlets:
              - "set-location"
            common_parameters:
              - "-erroraction"
            cmdlets:
              "get-childitem":
                regex_pattern: "x"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsReadOnlyValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*未知字段*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Invalid_Bool() {
        const string yaml = """
            safe_output_cmdlets:
              - "out-null"
            cwd_changing_cmdlets:
              - "set-location"
            common_parameters:
              - "-erroraction"
            cmdlets:
              "convertto-json":
                allow_all_flags: sometimes
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsReadOnlyValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*true / false*");
    }
}
