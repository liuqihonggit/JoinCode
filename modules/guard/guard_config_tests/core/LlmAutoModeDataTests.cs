namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="Core.Security.Services.LlmAutoModeData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class LlmAutoModeDataTests {
    private const string MinimalYaml = """
        command_separators:
          - ';'
        operation_summary_keys:
          - "path"
          - "url"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Security.Services.LlmAutoModeData.Default;
        data.CommandSeparators.Should().BeEquivalentTo(['&', '|', ';']);
        data.OperationSummaryKeys.Should().Equal(
            "file_path", "path", "url", "query", "pattern", "description", "name", "target", "action");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = Core.Security.Services.LlmAutoModeData.Parse(MinimalYaml, "test");
        data.CommandSeparators.Should().BeEquivalentTo([';']);
        data.OperationSummaryKeys.Should().Equal("path", "url");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Separators() {
        var act = () => Core.Security.Services.LlmAutoModeData.Parse(
            "operation_summary_keys: [\"path\"]", "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*command_separators*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Multi_Char_Separator() {
        const string yaml = """
            command_separators:
              - "&&"
            operation_summary_keys:
              - "path"
            """;

        var act = () => Core.Security.Services.LlmAutoModeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*单个字符*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Key() {
        const string yaml = """
            command_separators:
              - ';'
            operation_summary_keys:
              - "path"
              - "path"
            """;

        var act = () => Core.Security.Services.LlmAutoModeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
