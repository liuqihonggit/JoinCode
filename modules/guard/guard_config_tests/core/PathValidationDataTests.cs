namespace JoinCode.Tests.Guard;

// PathValidator 本身就是 Windows/Unix 系统路径守卫，断言必须用真实盘符字面量才有意义。
#pragma warning disable JCC1018

/// <summary>
/// <see cref="JoinCode.Abstractions.Security.Shell.PathValidationData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PathValidationDataTests {
    private const string MinimalYaml = """
        escape_patterns:
          '..': "Parent directory traversal"
          '~': "Home directory reference"
        dangerous_prefixes:
          - '/etc/'
          - 'C:\Windows'
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Abstractions.Security.Shell.PathValidationData.Default;
        data.EscapePatterns.Should().ContainKey("..");
        data.EscapePatterns[".."].Should().Be("Parent directory traversal");
        data.EscapePatterns.Should().ContainKey(@"\\");
        data.EscapePatterns.Should().ContainKey("//");
        data.EscapePatterns.Should().HaveCount(13);
        data.DangerousPrefixes.Should().Contain("/etc/");
        data.DangerousPrefixes.Should().Contain(@"C:\ProgramData");
        data.DangerousPrefixes.Should().HaveCount(18);
    }

    [Fact]
    public async Task PathValidator_Should_Delegate_To_Yml() {
        await using var validator = new JoinCode.Abstractions.Security.Shell.PathValidator();
        var command = JoinCode.Abstractions.Security.Shell.ShellCommand.Parse("cat ../secret.txt");
        var result = validator.ValidatePaths(command, Path.GetTempPath());
        result.IsValid.Should().BeFalse();
        result.Message.Should().Contain("escape pattern");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = JoinCode.Abstractions.Security.Shell.PathValidationData.Parse(MinimalYaml, "test");
        data.EscapePatterns.Should().HaveCount(2);
        data.EscapePatterns["~"].Should().Be("Home directory reference");
        data.DangerousPrefixes.Should().BeEquivalentTo(["/etc/", @"C:\Windows"]);
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Escape_Patterns() {
        var act = () => JoinCode.Abstractions.Security.Shell.PathValidationData.Parse(
            "dangerous_prefixes: ['/etc/']", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*escape_patterns*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Dangerous_Prefixes() {
        var act = () => JoinCode.Abstractions.Security.Shell.PathValidationData.Parse(
            "escape_patterns:\n  '..': \"Parent directory traversal\"", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*dangerous_prefixes*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Prefix() {
        const string yaml = """
            escape_patterns:
              '..': "Parent directory traversal"
            dangerous_prefixes:
              - '/etc/'
              - '/ETC/'
            """;

        var act = () => JoinCode.Abstractions.Security.Shell.PathValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Empty_Description() {
        const string yaml = """
            escape_patterns:
              '..': ""
            dangerous_prefixes:
              - '/etc/'
            """;

        var act = () => JoinCode.Abstractions.Security.Shell.PathValidationData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*说明不能为空*");
    }
}
