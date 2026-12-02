namespace JoinCode.Guard.Tests.Configuration.Yaml;

/// <summary>
/// <see cref="JoinCode.Abstractions.Utils.YamlJsonBridge"/> 对照测试 — 语法树级等价，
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
        var json = JoinCode.Abstractions.Utils.YamlJsonBridge.YamlToJson(Yaml, "test.yml");

        System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(json),
            System.Text.Json.Nodes.JsonNode.Parse(Json)).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void JsonToYaml_Then_YamlToJson_Should_RoundTrip() {
        var yaml = JoinCode.Abstractions.Utils.YamlJsonBridge.JsonToYaml(Json);
        var roundTrip = JoinCode.Abstractions.Utils.YamlJsonBridge.YamlToJson(yaml, "roundtrip.yml");

        System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(roundTrip),
            System.Text.Json.Nodes.JsonNode.Parse(Json)).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Keep_Quoted_Scalars_As_Strings() {
        var json = JoinCode.Abstractions.Utils.YamlJsonBridge.YamlToJson(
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
        var action = () => JoinCode.Abstractions.Utils.YamlJsonBridge.YamlToJson(
            "a: 1\na: 2\n", "dup.yml");

        action.Should().Throw<InvalidOperationException>().WithMessage("*dup.yml:2*");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Fail_On_Multiple_Documents() {
        var action = () => JoinCode.Abstractions.Utils.YamlJsonBridge.YamlToJson(
            "a: 1\n---\nb: 2\n", "multi.yml");

        action.Should().Throw<InvalidOperationException>().WithMessage("*一个 YAML 文档*");
    }

    [Fact]
    [Trait("Category", "Deterministic")]
    public void YamlToJson_Should_Report_Source_And_Line_On_Syntax_Error() {
        var action = () => JoinCode.Abstractions.Utils.YamlJsonBridge.YamlToJson(
            "a: [1, 2\n", "broken.yml");

        action.Should().Throw<InvalidOperationException>().WithMessage("*broken.yml:*");
    }
}
