namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="PsModeValidationData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PsModeValidationDataTests {
    private const string MinimalYaml = """
        accept_edits_allowed_cmdlets:
          - "set-content"
        link_item_types:
          - "symboliclink"
        cwd_changing_cmdlets:
          - "set-location"
        safe_output_cmdlets:
          - "out-null"
        common_aliases:
          "sc": "set-content"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Guard.Security.PowerShell.PsModeValidationData.Default;
        data.AcceptEditsAllowedCmdlets.Should().Contain("remove-item");
        data.LinkItemTypes.Should().Contain("junction");
        data.CwdChangingCmdlets.Should().Contain("push-location");
        data.SafeOutputCmdlets.Should().Contain("format-table");
        data.CommonAliases["sc"].Should().Be("set-content");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = JoinCode.Guard.Security.PowerShell.PsModeValidationData.Parse(MinimalYaml, "test");
        data.AcceptEditsAllowedCmdlets.Should().Contain("set-content");
        data.CommonAliases["SC"].Should().Be("set-content");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        const string yaml = """
            common_aliases:
              "sc": "set-content"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsModeValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*accept_edits_allowed_cmdlets*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Alias() {
        const string yaml = """
            accept_edits_allowed_cmdlets:
              - "set-content"
            link_item_types:
              - "symboliclink"
            cwd_changing_cmdlets:
              - "set-location"
            safe_output_cmdlets:
              - "out-null"
            common_aliases:
              "sc": "set-content"
              "SC": "set-item"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsModeValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
