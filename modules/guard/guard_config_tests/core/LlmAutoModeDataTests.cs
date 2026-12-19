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
        judge_system_prompt: |-
          judge system
        classification_prompt_template: |-
          <untrusted_data>
          工具: {{TOOL}}
          操作: {{OPERATION}}
          </untrusted_data>
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = Core.Security.Services.LlmAutoModeData.Default;
        data.CommandSeparators.Should().BeEquivalentTo(['&', '|', ';']);
        data.OperationSummaryKeys.Should().Equal(
            "file_path", "path", "url", "query", "pattern", "description", "name", "target", "action");
        data.JudgeSystemPrompt.Should().Contain("你是权限判定助手").And.Contain("必须 block");
        data.ClassificationPromptTemplate.Should().Contain("<untrusted_data>").And.Contain("</untrusted_data>");
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = Core.Security.Services.LlmAutoModeData.Parse(MinimalYaml, "test");
        data.CommandSeparators.Should().BeEquivalentTo([';']);
        data.OperationSummaryKeys.Should().Equal("path", "url");
        data.JudgeSystemPrompt.Should().Be("judge system");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_JudgePrompt() {
        var yaml = MinimalYaml.Replace("""
            judge_system_prompt: |-
              judge system
            """, string.Empty);

        var act = () => Core.Security.Services.LlmAutoModeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*judge_system_prompt*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Template_Without_Boundary() {
        var yaml = MinimalYaml.Replace("<untrusted_data>", "plain").Replace("</untrusted_data>", "plain");

        var act = () => Core.Security.Services.LlmAutoModeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*untrusted_data*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Placeholder() {
        var yaml = MinimalYaml.Replace("{{OPERATION}}", "op");

        var act = () => Core.Security.Services.LlmAutoModeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*{{OPERATION}}*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Placeholder() {
        var yaml = MinimalYaml.Replace("操作: {{OPERATION}}", "操作: {{OPERATION}} {{OPERATION}}");

        var act = () => Core.Security.Services.LlmAutoModeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*一次*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Unknown_Placeholder() {
        var yaml = MinimalYaml.Replace("操作: {{OPERATION}}", "操作: {{OPERATION}} {{UNKNOWN}}");

        var act = () => Core.Security.Services.LlmAutoModeData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*未知占位符*");
    }

    [Fact]
    public void RenderClassificationPrompt_Should_Replace_SinglePass() {
        var data = Core.Security.Services.LlmAutoModeData.Parse(MinimalYaml, "test");

        var rendered = data.RenderClassificationPrompt("tool-{{OPERATION}}", "op-{{TOOL}}");

        rendered.Should().Be("<untrusted_data>\n工具: tool-{{OPERATION}}\n操作: op-{{TOOL}}\n</untrusted_data>");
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
