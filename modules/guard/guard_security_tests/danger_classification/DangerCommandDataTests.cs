namespace Guard.Security.Tests;

/// <summary>
/// <see cref="DangerCommandData"/> yml 解析契约 — 内嵌表可用、snake_case 枚举映射、fail-closed 校验。
/// </summary>
public class DangerCommandDataTests {
    private const string MinimalYaml = """
        version: 1
        commands:
          - name: rm
            risk: file_deletion
            level: execution
            description: "文件删除"
          - name: ls
            risk: none
            level: safe
            description: "列目录"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        DangerCommandData.Default.Commands.Should().ContainKey("rm");
        DangerCommandData.Default.Commands["rm"].RiskType.Should().Be(CommandRisk.FileDeletion);
        DangerCommandData.Default.Commands["rm"].Level.Should().Be(CommandDangerLevel.Execution);
        DangerCommandData.Default.Commands["ls"].Level.Should().Be(CommandDangerLevel.Safe);
        DangerCommandData.Default.Commands["robocopy"].Level.Should().Be(CommandDangerLevel.Execution);
        DangerCommandData.Default.Commands.Should().ContainKey("jcc");
        DangerCommandData.Default.Commands["jcc"].Level.Should().Be(CommandDangerLevel.Safe);
        DangerCommandData.Default.Commands["jcc"].RiskType.Should().Be(CommandRisk.None);
    }

    [Fact]
    public void Parse_Should_Map_SnakeCase_Enums_And_Keep_Description() {
        var data = DangerCommandData.Parse(MinimalYaml, "test");

        data.Commands.Should().HaveCount(2);
        data.Commands["rm"].CommandName.Should().Be("rm");
        data.Commands["rm"].Description.Should().Be("文件删除");
    }

    [Fact]
    public void Parse_Should_Be_CaseInsensitive_On_CommandName() {
        var data = DangerCommandData.Parse(MinimalYaml, "test");

        data.Commands.ContainsKey("RM").Should().BeTrue();
    }

    [Fact]
    public void Parse_Should_Reject_Duplicate_Name() {
        const string yaml = """
            commands:
              - name: rm
                risk: file_deletion
                level: execution
                description: "a"
              - name: RM
                risk: none
                level: safe
                description: "b"
            """;

        var act = () => DangerCommandData.Parse(yaml, "dup.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*命令名 'RM' 重复*");
    }

    [Fact]
    public void Parse_Should_Reject_Unknown_Risk() {
        const string yaml = """
            commands:
              - name: rm
                risk: explode
                level: execution
                description: "a"
            """;

        var act = () => DangerCommandData.Parse(yaml, "risk.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*字段 'risk' 取值非法*");
    }

    [Fact]
    public void Parse_Should_Reject_Unknown_Level() {
        const string yaml = """
            commands:
              - name: rm
                risk: file_deletion
                level: lethal
                description: "a"
            """;

        var act = () => DangerCommandData.Parse(yaml, "level.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*字段 'level' 取值非法*");
    }

    [Fact]
    public void Parse_Should_Reject_Missing_Description() {
        const string yaml = """
            commands:
              - name: rm
                risk: file_deletion
                level: execution
            """;

        var act = () => DangerCommandData.Parse(yaml, "missing.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少必填字段 'description'*");
    }

    [Fact]
    public void Parse_Should_Reject_Empty_Commands() {
        const string yaml = """
            commands: []
            """;

        var act = () => DangerCommandData.Parse(yaml, "empty.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*'commands' 不能为空*");
    }
}
