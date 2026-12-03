namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="JoinCode.Abstractions.Security.Shell.BashRegexChecksData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class BashRegexChecksDataTests {
    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Abstractions.Security.Shell.BashRegexChecksData.Default;
        data.CommandPrefixSkips.Should().HaveCount(4);
        data.CommandPrefixSkips.Should().BeEquivalentTo(["command", "builtin", "noglob", "nocorrect"]);
        data.ShellOperators.Should().BeEquivalentTo([';', '|', '&', '<', '>']);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Table() {
        var data = JoinCode.Abstractions.Security.Shell.BashRegexChecksData.Parse(
            "command_prefix_skips: [\"command\", \"time\"]\nshell_operators: [\";\"]", "test");
        data.CommandPrefixSkips.Should().BeEquivalentTo(["command", "time"]);
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        var act = () => JoinCode.Abstractions.Security.Shell.BashRegexChecksData.Parse("version: 1", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*command_prefix_skips*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Entry() {
        var act = () => JoinCode.Abstractions.Security.Shell.BashRegexChecksData.Parse(
            "command_prefix_skips: [\"command\", \"command\"]\nshell_operators: [\";\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
