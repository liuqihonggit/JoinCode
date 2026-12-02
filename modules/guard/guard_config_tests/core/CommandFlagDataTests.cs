namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="CommandFlagData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class CommandFlagDataTests {
    private const string MinimalYaml = """
        non_git:
          file:
            "-i": required
            "--brief": none
        find_dangerous_args:
          - "-delete"
        tput_dangerous_flags:
          - "-S"
        tput_dangerous_capabilities:
          - "reset"
        lsof_dangerous_prefixes:
          - "+m"
        pyright_dangerous_flags:
          - "--watch"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        CommandFlagData.Default.NonGitFlags.Should().ContainKey("file");
        CommandFlagData.Default.NonGitFlags["file"]["--brief"].Should().Be(FlagArgType.None);
        CommandFlagData.Default.NonGitFlags["file"]["-i"].Should().Be(FlagArgType.Required);
        CommandFlagData.Default.FindDangerousArgs.Should().Contain("-exec");
        CommandFlagData.Default.TputDangerousCapabilities.Should().Contain("reset");
        CommandFlagData.Default.LsofDangerousPrefixes.Should().Contain("+m");
        CommandFlagData.Default.PyrightDangerousFlags.Should().Contain("--watch");
    }

    [Fact]
    public void Default_Should_Load_All_Commands() {
        string[] commands = [
            "file", "sort", "man", "netstat", "ps", "base64", "grep", "rg", "jq", "find",
            "checksum", "tree", "date", "hostname", "lsof", "pgrep", "ss", "fd", "xargs",
            "sed", "docker_logs", "docker_inspect", "docker_ps", "docker_images", "pyright",
        ];

        foreach (var command in commands) {
            CommandFlagData.Default.NonGitFlags.Should().ContainKey(command);
        }
    }

    [Fact]
    public void Parse_Should_Map_Arg_Types() {
        var data = CommandFlagData.Parse(MinimalYaml, "test");

        data.NonGitFlags["file"]["-i"].Should().Be(FlagArgType.Required);
        data.NonGitFlags["file"]["--brief"].Should().Be(FlagArgType.None);
        data.FindDangerousArgs.Should().ContainSingle().Which.Should().Be("-delete");
    }

    [Fact]
    public void Parse_Should_Reject_Missing_NonGit() {
        var act = () => CommandFlagData.Parse("version: 1", "missing.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少必填字段 'non_git'*");
    }

    [Fact]
    public void Parse_Should_Reject_Unknown_Arg_Type() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n").Replace(
            "\"--brief\": none",
            "\"--brief\": sometimes");

        var act = () => CommandFlagData.Parse(yaml, "bad-type.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*只允许 none / required / optional*");
    }

    [Fact]
    public void Parse_Should_Reject_Duplicate_Flag() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n").Replace(
            "    \"--brief\": none",
            "    \"--brief\": none\n    \"--BRIEF\": optional");

        var act = () => CommandFlagData.Parse(yaml, "dup.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*标志 '--BRIEF' 重复*");
    }
}
