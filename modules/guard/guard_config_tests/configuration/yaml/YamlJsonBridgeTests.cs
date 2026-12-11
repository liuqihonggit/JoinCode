namespace JoinCode.Guard.Tests.Configuration.Yaml;

/// <summary>
/// <see cref="JoinCode.Abstractions.Tools.YamlJsonBridge"/> 对照测试 — 语法树级等价，
/// 保证「用户写 yml、内部走 JSON DTO 绑定」不会产生结构或标量类型差异。
/// </summary>
public sealed class YamlJsonBridgeTests {
    private const string Yaml = """
        autoFetchModels: false
        cleanupPeriodDays: 30
        env:
          FOO: bar
          EMPTY: ""
        availableModels:
          - a
          - b
        fastMode: true
        """;

    private const string Json =
        """{"autoFetchModels":false,"cleanupPeriodDays":30,"env":{"FOO":"bar","EMPTY":""},"availableModels":["a","b"],"fastMode":true}""";

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Produce_Equivalent_Json() {
        var json = JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(Yaml, "test.yml");

        System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(json),
            System.Text.Json.Nodes.JsonNode.Parse(Json)).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void JsonToYaml_Then_YamlToJson_Should_RoundTrip() {
        var yaml = JoinCode.Abstractions.Tools.YamlJsonBridge.JsonToYaml(Json);
        var roundTrip = JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(yaml, "roundtrip.yml");

        System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(roundTrip),
            System.Text.Json.Nodes.JsonNode.Parse(Json)).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void JsonToYaml_FlowIndicatorsAndTemplates_Should_RoundTripAsStrings() {
        const string json = """{"statusline":{"format":"{model} {tokens}"},"brace":"{bogus}","bracket":"[a]","angle":"> cmd"}""";
        var yaml = JoinCode.Abstractions.Tools.YamlJsonBridge.JsonToYaml(json);
        var roundTrip = JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(yaml, "flow.yml");

        System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(roundTrip),
            System.Text.Json.Nodes.JsonNode.Parse(json)).Should().BeTrue("以流式指示符开头的字符串必须加引号，不能被 YAML 重新解析");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Keep_Quoted_Scalars_As_Strings() {
        var json = JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(
            """
            a: "001"
            b: 001
            c: "true"
            d: "null"
            e: 1.5
            """,
            "scalars.yml");

        json.Should().Contain("\"a\":\"001\"");
        // 裸 001 有前导零歧义，按字符串保留
        json.Should().Contain("\"b\":\"001\"");
        json.Should().Contain("\"c\":\"true\"");
        json.Should().Contain("\"d\":\"null\"");
        json.Should().Contain("\"e\":1.5");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Fail_On_Duplicate_Key() {
        var action = () => JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(
            "a: 1\na: 2\n", "dup.yml");

        action.Should().Throw<InvalidOperationException>().WithMessage("*dup.yml:2*");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Fail_On_Multiple_Documents() {
        var action = () => JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(
            "a: 1\n---\nb: 2\n", "multi.yml");

        action.Should().Throw<InvalidOperationException>().WithMessage("*一个 YAML 文档*");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Report_Source_And_Line_On_Syntax_Error() {
        var action = () => JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(
            "a: [1, 2\n", "broken.yml");

        action.Should().Throw<InvalidOperationException>().WithMessage("*broken.yml:*");
    }

    /// <summary>
    /// 回归：首次运行生成的默认 settings.yml 是纯注释模板，曾被当成「实际 0 个文档」的语法错误，
    /// 导致全新环境一启动就对自己写的文件报两次带异常栈的警告。纯注释/空白必须等价于空配置。
    /// </summary>
    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_CommentOnlyTemplate_Should_Be_EmptyObject() {
        const string template = """
            # 配置文件用户格式为 YAML；以下为可选项示例，取消注释后生效
            # provider: test-provider

            # 推理努力级别: low | medium | high
            # effortLevel: high
            """;

        JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson(template, "settings.yml")
            .Should().Be("{}", "纯注释模板 = 无用户覆盖");
        JoinCode.Abstractions.Tools.YamlJsonBridge.YamlToJson("   \n\n\t\n", "settings.yml")
            .Should().Be("{}", "空白文件同样等价于空配置");
    }
}
