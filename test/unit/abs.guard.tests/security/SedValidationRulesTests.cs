namespace Abs.Tests.Security;

public sealed class SedValidationRulesTests {
    [Fact]
    public void Detailed_SafeSubstitution_ReportsTraceAndSafeStage() {
        var d = SedValidation.ValidateDetailed("sed 's/a/b/g'");
        d.IsSafe.Should().BeTrue();
        d.Stage.Should().Be("safe");
        d.ReasonCode.Should().BeNull();
        d.RuleTrace.Should().ContainInOrder("non-empty", "allowed-command", "allowlist", "dangerous-ops", "safe");
    }

    [Fact]
    public void Detailed_DangerousWriteFlag_RejectedAtAllowlistStage() {
        var d = SedValidation.ValidateDetailed("sed 's/a/b/w /tmp/out'");
        d.IsSafe.Should().BeFalse();
        d.Stage.Should().Be("allowlist");
        d.ReasonCode.Should().Be("allowlist-rejected");
        d.RuleTrace.Should().ContainInOrder("non-empty", "allowed-command", "allowlist");
    }

    [Fact]
    public void Detailed_DangerousExpression_RejectedAtAllowlistOrDangerousOpsStage() {
        var d = SedValidation.ValidateDetailed("grep x file");
        d.IsSafe.Should().BeFalse();
        d.Stage.Should().Be("allowed-command");
        d.ReasonCode.Should().Be("command-not-allowed");
    }

    [Fact]
    public void Detailed_NonSedCommand_RejectsAtAllowedCommandStage() {
        var d = SedValidation.ValidateDetailed("grep x file");
        d.IsSafe.Should().BeFalse();
        d.Stage.Should().Be("allowed-command");
        d.ReasonCode.Should().Be("command-not-allowed");
    }

    [Fact]
    public void Detailed_EmptyCommand_RejectsAtNonEmptyStage() {
        var d = SedValidation.ValidateDetailed("   ");
        d.IsSafe.Should().BeFalse();
        d.Stage.Should().Be("non-empty");
        d.ReasonCode.Should().Be("empty-command");
    }

    [Fact]
    public void Rules_InvalidYaml_FailsClosedViaParser() {
        var act = () => SedValidationRules.Parse("version: 1\nallowed_commands: []\n", "test");
        act.Should().Throw<InvalidOperationException>();
    }
}