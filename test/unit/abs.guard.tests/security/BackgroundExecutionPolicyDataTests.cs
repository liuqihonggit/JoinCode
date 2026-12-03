namespace Abs.Tests.Security;

/// <summary>
/// <see cref="JoinCode.Abstractions.Security.BackgroundExecutionPolicyData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验、策略类委托一致。
/// </summary>
public sealed class BackgroundExecutionPolicyDataTests {
    private const string MinimalYaml = """
        allowed_tools:
          - "read"
        denied_tools:
          - "ask_user_question"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Abstractions.Security.BackgroundExecutionPolicyData.Default;
        data.AllowedTools.Should().HaveCount(15);
        data.AllowedTools.Should().Contain(["read", "bash", "enter_worktree"]);
        data.DeniedTools.Should().BeEquivalentTo(["ask_user_question", "confirm_action"]);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = JoinCode.Abstractions.Security.BackgroundExecutionPolicyData.Parse(MinimalYaml, "test");
        data.AllowedTools.Should().Equal("read");
        data.DeniedTools.Should().Equal("ask_user_question");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Denied_Tools() {
        var act = () => JoinCode.Abstractions.Security.BackgroundExecutionPolicyData.Parse("allowed_tools: [\"read\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*denied_tools*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Entry() {
        var act = () => JoinCode.Abstractions.Security.BackgroundExecutionPolicyData.Parse(
            "allowed_tools: [\"read\", \"READ\"]\ndenied_tools: [\"ask_user_question\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }

    [Fact]
    public void Policy_Should_Delegate_To_Yml() {
        JoinCode.Abstractions.Security.BackgroundExecutionPolicy.AllowedTools.Should().Equal(JoinCode.Abstractions.Security.BackgroundExecutionPolicyData.Default.AllowedTools);
        JoinCode.Abstractions.Security.BackgroundExecutionPolicy.DeniedTools.Should().Equal(JoinCode.Abstractions.Security.BackgroundExecutionPolicyData.Default.DeniedTools);
    }
}

