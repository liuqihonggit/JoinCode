namespace Guard.Security.Tests;

/// <summary>
/// platform_guard.yml 规则加载测试 — 默认规则完整、缺失/空表/非法正则 fail-closed。
/// </summary>
public class PlatformGuardRulesTests {
    [Fact]
    public void Default_ShouldLoadAllSections() {
        var rules = PlatformGuardRules.Default;

        rules.MutatingCommands.Should().Contain(["rm", "remove-item", "chmod", "format"]);
        rules.Windows.DisplayName.Should().Be("Windows");
        rules.MacOS.DisplayName.Should().Be("macOS");
        rules.Linux.DisplayName.Should().Be("Linux");
        rules.Windows.DeniedPathPrefixes.Should().NotBeEmpty();
        rules.Windows.ProtectedPaths.Should().NotBeEmpty();
        rules.MacOS.RawDevicePatterns.Should().NotBeEmpty();
        rules.Linux.RawDevicePatterns.Should().NotBeEmpty();
        rules.Linux.CriticalPaths.Should().Contain("/proc/sysrq-trigger");
    }

    [Theory]
    [InlineData("version: 2\n", "version")]
    [InlineData("version: 1\n", "缺少必填映射")]
    [InlineData("version: 1\ncommon:\n  mutating_commands: []\n  dangerous_command_patterns: [a]\n", "非空序列")]
    public void Parse_InvalidYaml_ShouldThrowFailClosed(string yaml, string expectedFragment) {
        var ex = Assert.Throws<InvalidOperationException>(() => PlatformGuardRules.Parse(yaml, "test.yml"));
        Assert.Contains(expectedFragment, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_BadRegex_ShouldThrowFailClosed() {
        var yaml = """
version: 1
common:
  mutating_commands: [rm]
  dangerous_command_patterns: ['(']
windows:
  display_name: Windows
  denied_path_prefixes: []
  raw_device_patterns: []
  critical_paths: []
  critical_path_patterns: []
  protected_paths: [x]
  protected_path_exceptions: []
  dangerous_command_patterns: []
macos:
  display_name: macOS
  denied_path_prefixes: []
  raw_device_patterns: []
  critical_paths: []
  critical_path_patterns: []
  protected_paths: [x]
  protected_path_exceptions: []
  dangerous_command_patterns: []
linux:
  display_name: Linux
  denied_path_prefixes: []
  raw_device_patterns: []
  critical_paths: []
  critical_path_patterns: []
  protected_paths: [x]
  protected_path_exceptions: []
  dangerous_command_patterns: []
""";
        var ex = Assert.Throws<InvalidOperationException>(() => PlatformGuardRules.Parse(yaml, "test.yml"));
        Assert.Contains("非法正则", ex.Message, StringComparison.Ordinal);
    }
}
