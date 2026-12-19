namespace Guard.Hooks.Tests.Defense;

/// <summary>删除闸门策略链 + YAML 规则测试 — ADR 0228：顺序、fail-closed、扩展点、DI 注入。</summary>
public class DeletionGateChainTests {
    private static DeletionFacts EmptyFacts(string targetPath = "/test/empty") => new() {
        TargetPath = targetPath,
        Status = DeletionPathStatus.Found,
    };

    [Fact]
    public void DefaultChain_ShouldExposeOrderedCompletePolicies() {
        var chain = DeletionGateChain.Default;

        chain.IsComplete.Should().BeTrue();
        chain.MissingRequiredPolicies.Should().BeEmpty();
        chain.Policies.Select(static p => p.Name).Should().Equal(
            "reparse-point-target",
            "reparse-point-subtree",
            "protected-path",
            "incomplete-scan",
            "unverifiable-scan",
            "build-artifact-allow",
            "hard-size",
            "hard-file-count",
            "caution-size",
            "non-empty",
            "truncation-or-ancestor",
            "empty-target-allow");
        chain.Policies.Select(static p => p.Order).Should().BeInAscendingOrder();
    }

    [Fact]
    public void MissingRequiredPolicy_ShouldFailClosedBlock() {
        var chain = new DeletionGateChain([new DeletionEmptyTargetAllowPolicy()]);

        chain.IsComplete.Should().BeFalse();
        chain.MissingRequiredPolicies.Should().Contain("protected-path");
        var decision = chain.Evaluate(new DeletionGateContext { Facts = EmptyFacts() });
        decision.Verdict.Should().Be(DeletionGateVerdict.Block, "YAML 漏注册/误禁用不能变成静默放行");
        decision.Reason.Should().Contain("策略缺失");
        decision.Reason.Should().Contain("fail-closed");
    }

    [Fact]
    public void PolicyException_ShouldFailClosedBlock() {
        var policies = DeletionGateChain.Default.Policies
            .Where(static p => p.Name != "protected-path")
            .Append(new ThrowingPolicy("protected-path", 30))
            .ToArray();
        var chain = new DeletionGateChain(policies);

        var decision = chain.Evaluate(new DeletionGateContext { Facts = EmptyFacts() });

        decision.Verdict.Should().Be(DeletionGateVerdict.Block);
        decision.Reason.Should().Contain("protected-path");
        decision.Reason.Should().Contain("fail-closed");
    }

    [Fact]
    public void CustomPolicy_ShouldJoinChainAndShortCircuitByOrder() {
        var probe = new RecordingPolicy("custom-audit", 65, DeletionGateVerdict.Block, "自定义策略命中");
        var chain = new DeletionGateChain(DeletionGateChain.Default.Policies.Append(probe));
        var facts = EmptyFacts() with { FileCount = 1, TotalBytes = 10 };

        var decision = chain.Evaluate(new DeletionGateContext { Facts = facts });

        probe.Called.Should().BeTrue("默认链在 65 之前没有给出决策时应执行扩展策略");
        decision.Verdict.Should().Be(DeletionGateVerdict.Block);
        decision.Reason.Should().Be("自定义策略命中");
    }

    [Fact]
    public void RulesYaml_ShouldDrivePathsAndPowerShellGuard() {
        var rules = DeletionGuardRules.Default;

        rules.DenySegments.Should().Contain(".git");
        rules.DatabaseExtensions.Should().Contain(".sqlite");
        rules.SensitiveUserSubdirectories.Should().Contain("Documents");
        rules.BuildArtifactSegments.Should().Contain("bin");
        rules.PowerShell.DeletionCommands.Should().Contain("remove-item");
        rules.PowerShell.ScriptDeletionPatterns.Should().NotBeEmpty();
    }

    [Fact]
    public void RulesYaml_MissingOrEmptyTable_ShouldThrowFailClosed() {
        var missing = """
            version: 1
            protected_paths:
              deny_segments: [.git]
              database_extensions: [.db]
              sensitive_user_subdirectories: [Documents]
            powershell:
              deletion_commands: [rm]
              encoded_command_flags: [-enc]
              file_script_flags: [-file]
              recursive_flags: [-recurse]
              filter_flags: [-include]
              script_deletion_patterns: ['(?i)rm']
            """;
        var emptyTable = missing + "\nbuild_artifact_segments: []\n";

        FluentActions.Invoking(() => DeletionGuardRules.Parse(missing, "test"))
            .Should().Throw<InvalidOperationException>().WithMessage("*build_artifact_segments*");
        FluentActions.Invoking(() => DeletionGuardRules.Parse(emptyTable, "test"))
            .Should().Throw<InvalidOperationException>().WithMessage("*build_artifact_segments*");
    }

    [Fact]
    public void UnifiedPathRules_TempAllowedButGitAndDatabaseUnderTempStillBlocked() {
        var temp = Path.GetTempPath();
        var normal = Path.Combine(temp, "jcc-delete-ok.txt");
        var gitConfig = Path.Combine(temp, "repo", ".git", "config");
        var database = Path.Combine(temp, "cache.sqlite");

        DeletionProtectedPathEvaluator.Evaluate(normal).Should().BeNull("系统临时目录是合法清理场景");
        DeletionProtectedPathEvaluator.Evaluate(gitConfig).Should().Contain(".git");
        DeletionProtectedPathEvaluator.Evaluate(database).Should().Contain("数据库");
        var gate = DeletionHardGate.Evaluate(EmptyFacts(gitConfig));
        gate.Verdict.Should().Be(DeletionGateVerdict.Block);
        gate.Reason.Should().Contain("受保护路径");
    }

    [Fact]
    public void ConfirmNode_ShouldUseInjectedChain() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.WriteAllText("/test/ai/a.txt", "x");
        var custom = new RecordingPolicy("custom-block", 15, DeletionGateVerdict.Block, "链注入生效");
        var chain = new DeletionGateChain(DeletionGateChain.Default.Policies.Append(custom));
        var node = new DeletionConfirmNode(new DeletionFactsProvider(fs), new ArgvHashNode(), chain);

        var blocked = node.TryEvaluate("Remove-Item /test/ai/a.txt", null, null, null, out var message);

        blocked.Should().BeTrue();
        custom.Called.Should().BeTrue("DeletionConfirmNode 必须走注入的策略链，而不是旁路默认静态链");
        message.Should().Contain("链注入生效");
    }

    private sealed class ThrowingPolicy(string name, int order) : IDeletionGatePolicy {
        public string Name => name;
        public int Order => order;
        public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class RecordingPolicy(string name, int order, DeletionGateVerdict verdict, string reason)
        : IDeletionGatePolicy {
        public bool Called { get; private set; }
        public string Name => name;
        public int Order => order;

        public bool TryEvaluate(DeletionGateContext context, [NotNullWhen(true)] out DeletionGateDecision? decision) {
            Called = true;
            decision = new DeletionGateDecision(verdict, reason);
            return true;
        }
    }
}