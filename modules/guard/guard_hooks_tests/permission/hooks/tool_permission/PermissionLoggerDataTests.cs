namespace Core.Tests.Hooks.ToolPermission;

/// <summary>
/// <see cref="Core.Hooks.ToolPermission.PermissionLoggerData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PermissionLoggerDataTests {
    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Hooks.ToolPermission.PermissionLoggerData.Default;
        data.CodeEditingTools.Should().BeEquivalentTo(["write", "edit", "notebook_edit"]);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Table() {
        var data = Core.Hooks.ToolPermission.PermissionLoggerData.Parse(
            "code_editing_tools: [\"edit\"]", "test");
        data.CodeEditingTools.Should().Equal("edit");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        var act = () => Core.Hooks.ToolPermission.PermissionLoggerData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*code_editing_tools*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Entry() {
        var act = () => Core.Hooks.ToolPermission.PermissionLoggerData.Parse(
            "code_editing_tools: [\"write\", \"WRITE\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
