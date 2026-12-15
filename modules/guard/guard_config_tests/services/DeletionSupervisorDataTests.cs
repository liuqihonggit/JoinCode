namespace JoinCode.Tests.Guard;

/// <summary>删除主管审核规范 YAML 解析契约 — 缺字段 fail-closed，默认资源可用（ADR 0214）。</summary>
public class DeletionSupervisorDataTests {
    private const string MinimalYaml = """
        system_prompt: "你是删除主管"
        review_checklist:
          - "目标在项目内"
        build_artifact_policy: "编译产物可删"
        shell_policy: "PowerShell 直拦"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Security.Services.DeletionSupervisorData.Default;

        data.SystemPrompt.Should().Contain("删除主管");
        data.ReviewChecklist.Should().NotBeEmpty();
        data.BuildArtifactPolicy.Should().Contain("编译产物");
        data.MaxRecent.Should().BeGreaterThan(0);
        data.MaxNotesChars.Should().BeGreaterThan(512);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Rules() {
        var data = Core.Security.Services.DeletionSupervisorData.Parse(MinimalYaml, "test");

        data.SystemPrompt.Should().Be("你是删除主管");
        data.ReviewChecklist.Should().Equal("目标在项目内");
        data.MaxRecent.Should().Be(20, "缺省记忆条数");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Checklist() {
        const string yaml = """
            system_prompt: "x"
            build_artifact_policy: "y"
            shell_policy: "z"
            """;

        var act = () => Core.Security.Services.DeletionSupervisorData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*review_checklist*");
    }
}