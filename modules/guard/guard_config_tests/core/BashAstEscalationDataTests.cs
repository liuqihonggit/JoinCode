namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="BashAstEscalationData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class BashAstEscalationDataTests {
    private const string MinimalYaml = """
        escalating_checks:
          - "jqSystemFunction"
          - "midWordHash"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Abstractions.Security.Shell.BashAstEscalationData.Default;
        data.EscalatingChecks.Should().BeEquivalentTo([
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.JqSystemFunction,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.IfsInjection,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.ControlCharacters,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.UnicodeWhitespace,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.MidWordHash,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.BackslashEscapedOperators,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.ProcEnvironAccess,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.CommentQuoteDesync,
        ]);
    }

    [Fact]
    public void Escalator_Should_Delegate_To_Yml() {
        JoinCode.Abstractions.Security.Shell.BashAstRiskEscalator.EscalatingChecks
            .Should().BeEquivalentTo(JoinCode.Abstractions.Security.Shell.BashAstEscalationData.Default.EscalatingChecks);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Checks() {
        var data = JoinCode.Abstractions.Security.Shell.BashAstEscalationData.Parse(MinimalYaml, "test");
        data.EscalatingChecks.Should().BeEquivalentTo([
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.JqSystemFunction,
            JoinCode.Abstractions.Security.Shell.BashSecurityCheckId.MidWordHash,
        ]);
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Checks() {
        var act = () => JoinCode.Abstractions.Security.Shell.BashAstEscalationData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*escalating_checks*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Unknown_Check() {
        const string yaml = """
            escalating_checks:
              - "notARealCheck"
            """;

        var act = () => JoinCode.Abstractions.Security.Shell.BashAstEscalationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*notARealCheck*BashSecurityCheckId*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Check() {
        const string yaml = """
            escalating_checks:
              - "jqSystemFunction"
              - "JQSYSTEMFUNCTION"
            """;

        var act = () => JoinCode.Abstractions.Security.Shell.BashAstEscalationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
