namespace Guard.Security.Tests;

/// <summary>CommandDangerClassifier 有序规则链与规则 YAML 数据测试。</summary>
public class CommandDangerRuleChainTests {
    private readonly CommandDangerClassifier _classifier = new();

    [Fact]
    public void SignalRules_Order_IsStableAndUnknownIsLast() {
        CommandDangerClassifier.SignalRules.Select(r => r.RuleId).Should().ContainInOrder(
            "command-name", "argument-risk", "combination-risk", "recurse-force-heuristic", "unknown-command-default");
        CommandDangerClassifier.SignalRules[^1].RuleId.Should().Be("unknown-command-default");
    }

    [Fact]
    public void Classify_GitPush_ReportsRuleIdAndTrace() {
        var result = _classifier.Classify("git push origin main");
        result.Level.Should().Be(CommandDangerLevel.Execution);
        result.RuleId.Should().Be("git-irreversible-subcommand");
        result.RuleTrace.Should().Contain("git-rule");
    }

    [Fact]
    public void Classify_UnknownCommand_DefaultUnknownRuleAtTail() {
        var result = _classifier.Classify("zz-unregistered-cmd --flag");
        result.Level.Should().Be(CommandDangerLevel.Unknown);
        result.RuleId.Should().Be("unknown-command-default");
        result.RuleTrace.Should().Contain("unknown-command-default");
        result.RuleTrace.Should().Contain(t => t == "unknown-command-default:Unknown");
    }

    [Fact]
    public void Classify_DangerousDeletion_ReportsHitRuleAndLevel() {
        var result = _classifier.Classify("rm -rf ./build");
        result.Level.Should().Be(CommandDangerLevel.Execution);
        result.RuleId.Should().NotBeNullOrEmpty();
        result.RuleTrace.Should().Contain(t => t.Contains(":Execution", StringComparison.Ordinal));
    }

    [Fact]
    public void GitRulesYaml_LoadsConditionalAndIrreversibleEntries() {
        var git = DangerRuleData.Default.GitRules;
        git.Command.Should().Be("git");
        git.ConditionalReadOnly.Should().Contain(r => r.Subcommand == "branch");
        git.Irreversible.UnconditionalSubcommands.Should().Contain("push");
        DangerRuleData.Default.DeletionHeuristic.RecurseFlags.Should().Contain("-r");
        DangerRuleData.Default.Win32LongPathPrefixes.Should().Contain("\\\\?\\");
    }
}