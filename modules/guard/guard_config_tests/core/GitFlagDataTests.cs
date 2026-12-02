namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="GitFlagData"/> yml 解析契约 — 内嵌表可用、include 合并顺序、fail-closed 校验。
/// </summary>
public class GitFlagDataTests {
    private const string MinimalYaml = """
        groups:
          common:
            "--all": none
            "--quiet": none
        commands:
          "git log":
            include: [common]
            flags:
              "--all": required
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        GitFlagData.Default.Groups.Should().ContainKey("stat");
        GitFlagData.Default.Commands.Should().ContainKey("git diff");

        var diff = GitFlagData.Default.Get("git diff");
        diff["--stat"].Should().Be(FlagArgType.None);      // 来自 stat 组
        diff["--dirstat"].Should().Be(FlagArgType.None);   // 命令自身
        diff["--color"].Should().Be(FlagArgType.Optional); // 来自 color 组
    }

    [Fact]
    public void Default_GitAnnotate_Should_Reuse_Blame_Group() {
        var blame = GitFlagData.Default.Get("git blame");
        var annotate = GitFlagData.Default.Get("git annotate");

        annotate.Should().BeEquivalentTo(blame);
        annotate["--line-porcelain"].Should().Be(FlagArgType.None);
    }

    [Fact]
    public void Parse_Should_Merge_Groups_Then_Command_Flags() {
        var data = GitFlagData.Parse(MinimalYaml, "test");

        var flags = data.Get("git log");
        flags.Should().HaveCount(2);
        flags["--all"].Should().Be(FlagArgType.Required); // 命令自身覆盖组
        flags["--quiet"].Should().Be(FlagArgType.None);
    }

    [Fact]
    public void Parse_Should_Fail_On_Unknown_Group() {
        const string yaml = """
            groups:
              common:
                "--all": none
            commands:
              "git log":
                include: [missing]
            """;

        Action act = () => GitFlagData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*未定义的标志组*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Empty_Command() {
        const string yaml = """
            groups:
              common:
                "--all": none
            commands:
              "git log": {}
            """;

        Action act = () => GitFlagData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*不能为空*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Invalid_Flag_Value() {
        const string yaml = """
            groups:
              common:
                "--all": sometimes
            commands:
              "git log":
                include: [common]
            """;

        Action act = () => GitFlagData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*none / required / optional*");
    }
}
