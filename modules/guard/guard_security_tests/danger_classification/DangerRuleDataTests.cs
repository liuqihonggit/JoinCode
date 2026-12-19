namespace Guard.Security.Tests;

/// <summary>
/// <see cref="DangerRuleData"/> yml 解析契约 — 内嵌表可用、作用域标记、fail-closed 校验。
/// </summary>
public class DangerRuleDataTests {
    private const string MinimalYaml = """
        flags:
          - flag: "-r"
            risk: recursive_operation
            level: execution
            description: "递归"
            applies_to: destructive
        combinations:
          - patterns: ["rm", "-rf"]
            risk: recursive_operation
            level: execution
            description: "递归强制删除"
        dangerous_patterns:
          - pattern: "rm -rf /"
            description: "删除根目录"
        dangerous_paths:
          "/": dangerous
        risk_to_level:
          file_deletion: execution
        interpreter_commands:
          - "bash"
        command_executor_commands:
          - "xargs"
        command_wrapper_commands:
          - "sudo"
        inline_exec_flags:
          - "-exec"
        risk_priority:
          - path_escape
          - file_deletion
        win32_long_path_prefixes:
          - '\\?\'
        deletion_heuristic:
          recurse_flags: ["-r"]
          force_flags: ["-f"]
          short_flag_prefix: "-"
          short_recurse_chars: ["r"]
          short_force_chars: ["f"]
          root_targets: ["/"]
        git_rules:
          command: "git"
          no_args_read_only: true
          conditional_read_only:
            - subcommand: "branch"
              deny_flags: ["-D"]
          irreversible:
            unconditional_subcommands: ["push"]
            second_position:
              stash: ["drop"]
            delete_flag_subcommands:
              branch: ["-D"]
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        DangerRuleData.Default.Flags.Should().Contain(f => f.Flag == "-r");
        DangerRuleData.Default.Combinations.Should().Contain(c =>
            c.LowerPatterns.Contains("rm") && c.LowerPatterns.Contains("-rf"));
        DangerRuleData.Default.DangerousPatterns.Should().Contain(p => p.Pattern == "rm -rf /");
        DangerRuleData.Default.DangerousPaths["/"].Should().Be(CommandDangerLevel.Dangerous);
        DangerRuleData.Default.RiskToLevel[CommandRisk.FileDeletion].Should().Be(CommandDangerLevel.Execution);
        DangerRuleData.Default.InterpreterCommands.Should().Contain("bash");
        DangerRuleData.Default.CommandExecutorCommands.Should().Contain("xargs");
        DangerRuleData.Default.CommandWrapperCommands.Should().Contain("sudo");
        DangerRuleData.Default.InlineExecFlags.Should().Contain("-exec");
        DangerRuleData.Default.RiskPriority[0].Should().Be(CommandRisk.PathEscape);
    }

    [Fact]
    public void Parse_Should_Map_Flags_And_Scope() {
        var data = DangerRuleData.Parse(MinimalYaml, "test");

        data.Flags.Should().ContainSingle();
        data.Flags[0].Flag.Should().Be("-r");
        data.Flags[0].RiskType.Should().Be(CommandRisk.RecursiveOperation);
        data.Flags[0].Level.Should().Be(CommandDangerLevel.Execution);
        data.Flags[0].AppliesToDestructive.Should().BeTrue("applies_to: destructive 只对删除/写类命令生效");
    }

    [Fact]
    public void Parse_Should_Reject_Unknown_AppliesTo() {
        var yaml = MinimalYaml.Replace("applies_to: destructive", "applies_to: everything");

        var act = () => DangerRuleData.Parse(yaml, "scope.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*字段 'applies_to' 取值非法*");
    }

    [Fact]
    public void Parse_Should_Reject_Duplicate_Flag_Ignoring_Case() {
        const string yaml = """
            flags:
              - flag: "-r"
                risk: recursive_operation
                level: execution
                description: "a"
              - flag: "-R"
                risk: recursive_operation
                level: execution
                description: "b"
            """;

        var act = () => DangerRuleData.Parse(yaml, "dup-flag.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*参数 '-R' 重复*");
    }

    [Fact]
    public void Parse_Should_Reject_NonLowercase_Combination_Pattern() {
        var yaml = MinimalYaml.Replace("[\"rm\", \"-rf\"]", "[\"RM\", \"-rf\"]");

        var act = () => DangerRuleData.Parse(yaml, "pattern-case.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*必须小写*");
    }

    [Fact]
    public void Parse_Should_Reject_Missing_Flags() {
        var act = () => DangerRuleData.Parse("version: 1", "missing-flags.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少必填字段 'flags'*");
    }

    [Fact]
    public void Parse_Should_Reject_Duplicate_Interpreter_Command_Ignoring_Case() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n").Replace(
            "interpreter_commands:\n  - \"bash\"",
            "interpreter_commands:\n  - \"bash\"\n  - \"BASH\"");

        var act = () => DangerRuleData.Parse(yaml, "dup-interpreter.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*'interpreter_commands' 元素 'BASH' 重复*");
    }

    [Fact]
    public void Parse_Should_Reject_RiskPriority_None() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n")
            .Replace("risk_priority:\n  - path_escape", "risk_priority:\n  - none");

        var act = () => DangerRuleData.Parse(yaml, "priority-none.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*'risk_priority' 不能包含 'none'*");
    }

    [Fact]
    public void Parse_Should_Reject_Empty_DangerousPaths() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n")
            .Replace("dangerous_paths:\n  \"/\": dangerous", "dangerous_paths: {}");

        var act = () => DangerRuleData.Parse(yaml, "empty-paths.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*'dangerous_paths' 不能为空*");
    }
}
