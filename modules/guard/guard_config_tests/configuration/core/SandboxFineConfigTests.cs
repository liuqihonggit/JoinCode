namespace Guard.Tests.Configuration;

/// <summary>
/// 沙箱细粒度配置（Claude Code 2.1.346 / 2.1.352 / 2.1.354）— 三个新键的 DTO 反序列化与映射到 SandboxConfig，
/// 以及 <see cref="SandboxAskGate"/>（filesystem.ask 命中判定）与 <see cref="SandboxRepoGate"/>（allowNewRepositories 仓库创建判定）的真值表。
/// </summary>
public class SandboxFineConfigTests {
    [Fact]
    public void Given_细粒度配置JSON_When_反序列化并映射_Then_三个键进入SandboxConfig() {
        var json = """
            {
              "current": {
                "sandbox": {
                  "allowNewRepositories": true,
                  "network": { "allowLocalPorts": [3000, 8080] },
                  "filesystem": { "ask": ["/etc/keys", "~/vault"] }
                }
              }
            }
            """;

        var settings = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson);
        settings.Should().NotBeNull();
        var config = SettingsMapper.ApplySandboxSettings(new WorkflowConfig(), settings);

        config.Sandbox.AllowNewRepositories.Should().BeTrue();
        config.Sandbox.Network.AllowLocalPorts.Select(p => p.Value).Should().Equal(3000, 8080);
        config.Sandbox.Filesystem.Ask.Should().Equal("/etc/keys", "~/vault");
    }

    [Fact]
    public void Given_细粒度配置缺席_When_取默认值_Then_空清单与关闭() {
        var config = new SandboxConfig();

        config.AllowNewRepositories.Should().BeFalse("基准 allowNewRepositories 缺省关闭");
        config.Network.AllowLocalPorts.Should().BeEmpty();
        config.Filesystem.Ask.Should().BeEmpty();
    }

    [Fact]
    public void Given_allowLocalPorts含越界端口_When_映射_Then_fail_fast而非静默丢弃() {
        var json = """
            { "current": { "sandbox": { "network": { "allowLocalPorts": [70000] } } } }
            """;
        var settings = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.SettingsJson);

        var act = () => SettingsMapper.ApplySandboxSettings(new WorkflowConfig(), settings);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData("cat /etc/keys/id_rsa", new string[] { "/etc/keys" }, "/etc/keys")]
    [InlineData("cat \"/etc/keys/id_rsa\"", new string[] { "/etc/keys" }, "/etc/keys")]
    [InlineData("echo x=/etc/keys", new string[] { "/etc/keys" }, "/etc/keys")]
    [InlineData("ls secrets/a.txt", new string[] { "secrets" }, "secrets")]
    [InlineData("python tool.py && cat ~/vault/a", new string[] { "~/vault/" }, "~/vault/")]
    public void Given_命令引用ask路径_When_FindMatch_Then_命中(string input, string[] entries, string expected) {
        SandboxAskGate.FindMatch(input, entries).Should().Be(expected);
    }

    [Theory]
    [InlineData("cat /etc/keys.bak", new string[] { "/etc/keys" })]
    [InlineData("ls secrets.bak", new string[] { "secrets" })]
    [InlineData("echo foo/secrets/a", new string[] { "secrets" })]
    [InlineData("cat /etc/keys", new string[0])]
    public void Given_命令未按边界引用ask路径_When_FindMatch_Then_不误命中(string input, string[] entries) {
        SandboxAskGate.FindMatch(input, entries).Should().BeNull();
    }

    [Fact]
    public void Given_空白命令或空清单_When_Matches_Then_false() {
        SandboxAskGate.Matches(null, ["secrets"]).Should().BeFalse();
        SandboxAskGate.Matches("cat secrets/a", []).Should().BeFalse();
        SandboxAskGate.Matches("cat secrets/a", null).Should().BeFalse();
    }

    [Fact]
    public void Given_波浪线ask条目_When_命令用展开后HOME路径_Then_命中() {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home)) return;
        var command = $"cat {home.TrimEnd('/', '\\')}/vault/a.txt";

        SandboxAskGate.Matches(command, ["~/vault"]).Should().BeTrue();
    }

    [Theory]
    [InlineData("git init", true)]
    [InlineData("git clone https://example.com/repo.git", true)]
    [InlineData("FOO=1 git -C sub init", true)]
    [InlineData("git -c core.autocrlf=false clone repo", true)]
    [InlineData("ls && git clone repo", true)]
    [InlineData("\"/usr/bin/git\" init", true)]
    [InlineData("git status", false)]
    [InlineData("git commit -m init", false)]
    [InlineData("echo git init", false)]
    [InlineData("github init", false)]
    [InlineData("", false)]
    public void Given_命令_When_IsRepositoryCreation_Then_仅git_init或clone命中(string input, bool expected) {
        SandboxRepoGate.IsRepositoryCreation(input).Should().Be(expected);
    }
}
