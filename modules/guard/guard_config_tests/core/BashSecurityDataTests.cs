namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="BashSecurityData"/> yml 解析契约 — 内嵌词表可用、fail-closed 校验。
/// </summary>
public class BashSecurityDataTests {
    private const string MinimalYaml = """
        eval_like_builtins:
          - "eval"
        zsh_dangerous_builtins:
          - "zmodload"
        shell_keywords:
          - "if"
        subscript_eval_flags:
          test:
            - "-v"
        test_arith_cmp_ops:
          - "-eq"
        bare_subscript_name_builtins:
          - "read"
        read_data_flags:
          - "-p"
        safe_env_vars:
          - "HOME"
        special_var_names:
          - "?"
        structural_types:
          - "program"
        separator_types:
          - ";"
        declaration_commands:
          - "export"
        safe_wrapper_commands:
          - "timeout"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        BashSecurityData.Default.EvalLikeBuiltins.Should().Contain("eval");
        BashSecurityData.Default.ZshDangerousBuiltins.Should().Contain("zmodload");
        BashSecurityData.Default.SubscriptEvalFlags["test"].Should().Contain("-v");
        BashSecurityData.Default.SafeWrapperCommands.Should().Contain("env");
    }

    [Fact]
    public void Constants_Should_Delegate_To_Data() {
        BashSecurityConstants.EvalLikeBuiltins.Should().BeSameAs(BashSecurityData.Default.EvalLikeBuiltins);
        BashSecurityConstants.SubscriptEvalFlagsTest.Should().BeSameAs(
            BashSecurityData.Default.SubscriptEvalFlags["test"]);
    }

    [Fact]
    public void Parse_Should_Map_Tables() {
        var data = BashSecurityData.Parse(MinimalYaml, "test");

        data.EvalLikeBuiltins.Should().ContainSingle().Which.Should().Be("eval");
        data.SubscriptEvalFlags["test"].Should().ContainSingle().Which.Should().Be("-v");
        data.SafeEnvVars.Should().Contain("HOME");
    }

    [Fact]
    public void Parse_Should_Reject_Missing_Key() {
        var act = () => BashSecurityData.Parse("version: 1", "missing.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少必填字段*");
    }

    [Fact]
    public void Parse_Should_Reject_Duplicate_Element() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n").Replace(
            "  - \"eval\"",
            "  - \"eval\"\n  - \"EVAL\"");

        var act = () => BashSecurityData.Parse(yaml, "dup.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*重复*");
    }

    [Fact]
    public void Parse_Should_Reject_Empty_List() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n").Replace(
            "zsh_dangerous_builtins:\n  - \"zmodload\"",
            "zsh_dangerous_builtins: []");

        var act = () => BashSecurityData.Parse(yaml, "empty.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*'zsh_dangerous_builtins' 不能为空*");
    }
}
