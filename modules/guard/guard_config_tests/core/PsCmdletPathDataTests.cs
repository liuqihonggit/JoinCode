namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="PsCmdletPathData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PsCmdletPathDataTests {
    private const string MinimalYaml = """
        cmdlets:
          "set-content":
            operation: "write"
            path_params: ["-path"]
            known_switches: ["-force"]
            known_value_params: ["-value"]
          "new-item":
            operation: "write"
            path_params: ["-path"]
            known_switches: []
            known_value_params: ["-itemtype"]
            leaf_only_path_params: ["-name"]
            optional_write: true
          "get-content":
            operation: "read"
            path_params: ["-path"]
            known_switches: []
            known_value_params: ["-encoding"]
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Guard.Security.PowerShell.PsCmdletPathData.Default;
        data.Cmdlets.Should().ContainKey("set-content");
        data.Cmdlets["set-content"].OperationType.Should().Be(JoinCode.Abstractions.Security.Shell.FileOperationType.Write);
        data.Cmdlets["set-content"].PathParams.Should().Contain("-literalpath");
        data.Cmdlets["get-content"].OperationType.Should().Be(JoinCode.Abstractions.Security.Shell.FileOperationType.Read);
        data.Cmdlets["new-item"].LeafOnlyPathParams.Should().Contain("-name");
        data.Cmdlets["invoke-webrequest"].OptionalWrite.Should().BeTrue();
        data.Cmdlets["invoke-webrequest"].PositionalSkip.Should().Be(1);
        data.Cmdlets["get-winevent"].KnownSwitches.Should().BeEmpty();
    }

    [Fact]
    public void Registry_Should_Delegate_To_Yml() {
        if (!JoinCode.Guard.Security.PowerShell.PsCmdletPathRegistry.TryGetConfig("ni", out var viaAlias)) {
            throw new InvalidOperationException("别名 'ni' 未能解析到路径配置");
        }
        var fromYml = JoinCode.Guard.Security.PowerShell.PsCmdletPathData.Default.Cmdlets["new-item"];
        viaAlias.PathParams.Should().BeEquivalentTo(fromYml.PathParams);
        viaAlias.LeafOnlyPathParams.Should().BeEquivalentTo(fromYml.LeafOnlyPathParams);
        viaAlias.OperationType.Should().Be(fromYml.OperationType);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = JoinCode.Guard.Security.PowerShell.PsCmdletPathData.Parse(MinimalYaml, "test");
        data.Cmdlets.Should().HaveCount(3);
        data.Cmdlets["new-item"].LeafOnlyPathParams.Should().Equal("-name");
        data.Cmdlets["new-item"].OptionalWrite.Should().BeTrue();
        data.Cmdlets["get-content"].OperationType.Should().Be(JoinCode.Abstractions.Security.Shell.FileOperationType.Read);
        data.Cmdlets["get-content"].PathParams.Should().Equal("-path");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Cmdlets() {
        var act = () => JoinCode.Guard.Security.PowerShell.PsCmdletPathData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*cmdlets*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Illegal_Operation() {
        const string yaml = """
            cmdlets:
              "set-content":
                operation: "delete"
                path_params: ["-path"]
                known_switches: []
                known_value_params: []
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsCmdletPathData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*operation*read / write*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Param() {
        const string yaml = """
            cmdlets:
              "set-content":
                operation: "write"
                path_params: ["-path", "-PATH"]
                known_switches: []
                known_value_params: []
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsCmdletPathData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
