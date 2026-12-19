namespace McpToolRegistry.Tests;

public sealed class CollapseClassifierDataTests {
    private const string MinimalYaml = """
        schema_version: 1
        thresholds:
          short_text: 200
          long_text: 2000
          list_item: 10
          line_count: 30
          short_text_max_lines: 5
          code_block_collapse: 500
          code_block_min_ratio: 0.3
          preview_text_short: 100
          preview_text_medium: 150
          image_collapse_max_bytes: 1048576
        priorities:
          error: 100
          image: 90
          binary: 85
          json: 80
          code_block: 70
          table: 60
          list: 50
          long_text: 40
          short_text_medium: 20
          short_text: 10
          none: 0
        patterns:
          code_block: '```[\s\S]*?```|`[^`]+`'
          table: '\|[^\r\n]+\|\r?\n\|[-:\s|]+\|\r?\n(?:\|[^\r\n]+\|\r?\n?)+'
          list: '^(\s*[-*+]\s+|\s*\d+\.\s+)'
          list_multiline: true
        templates:
          error_title: 错误信息
          json_title: JSON 数据
          code_block_title: 代码块
          table_title: 表格数据
          list_title: "列表 ({count} 项)"
          long_text_title: "长文本 ({length} 字符, {lineCount} 行)"
          image_title: "图像数据 ({size})"
          image_preview: "[{mime}] {size}"
          binary_title: "二进制数据 ({size})"
          binary_preview: "{size}"
        chains:
          classify:
            - error
            - image
            - binary
            - json
            - code-block
            - table
            - list
            - long-text
            - short-text
            - none
        """;

    [Fact]
    public void Default_LoadsGoldenOrderAndThresholds() {
        var data = CollapseClassifierData.Default;

        data.Chain.Should().Equal(CollapseClassifierData.KnownRuleIds);
        data.Thresholds.ShortText.Should().Be(200);
        data.Thresholds.LongText.Should().Be(2000);
        data.Thresholds.ImageCollapseMaxBytes.Should().Be(1048576);
        data.PriorityOf("error").Should().Be(100);
        data.PriorityOf("short_text").Should().Be(10);
        data.PriorityOf("short_text_medium").Should().Be(20);
        data.PriorityOf("none").Should().Be(0);
        data.Templates.ListTitle.Should().Contain("{count}");
    }

    [Fact]
    public void Parse_ValidYaml_CompilesPatternsAndKeepsChain() {
        var data = CollapseClassifierData.Parse(MinimalYaml, "test");

        data.Chain.Should().Equal(CollapseClassifierData.KnownRuleIds);
        data.CodeBlockRegex.IsMatch("```csharp\ncode\n```").Should().BeTrue();
        data.ListRegex.IsMatch("- item").Should().BeTrue();
    }

    [Fact]
    public void Parse_UnknownTopLevelKey_FailFast() {
        var act = () => CollapseClassifierData.Parse(MinimalYaml + "\nunknown: 1\n", "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知字段*");
    }

    [Fact]
    public void Parse_UnknownRuleId_FailFast() {
        var yaml = MinimalYaml.Replace("    - none", "    - no-such-rule");

        var act = () => CollapseClassifierData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*未知规则*");
    }

    [Fact]
    public void Parse_DuplicateRuleId_FailFast() {
        var yaml = MinimalYaml.Replace("    - none", "    - error");

        var act = () => CollapseClassifierData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*重复*");
    }

    [Fact]
    public void Parse_InvalidRegex_FailFast() {
        var yaml = MinimalYaml.Replace("code_block: '```[\\s\\S]*?```|`[^`]+`'", "code_block: '[unclosed'");

        var act = () => CollapseClassifierData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*正则*");
    }

    [Fact]
    public void Parse_MissingTemplatePlaceholder_FailFast() {
        var yaml = MinimalYaml.Replace("long_text_title: \"长文本 ({length} 字符, {lineCount} 行)\"", "long_text_title: \"长文本\"");

        var act = () => CollapseClassifierData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*占位符*");
    }

    [Fact]
    public void Parse_InvalidThresholdRatio_FailFast() {
        var yaml = MinimalYaml.Replace("code_block_min_ratio: 0.3", "code_block_min_ratio: 1.5");

        var act = () => CollapseClassifierData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*code_block_min_ratio*");
    }
}