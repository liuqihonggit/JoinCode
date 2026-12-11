namespace Host.Tests.Cli;

/// <summary>
/// 固定输出格式命令（tool/experience/slash_call/schema）不能静默忽略 <c>--json</c>/<c>--format</c>。
/// <para>回归自真实走查：`jcc --json tool find read` 输出人类文本并且 exit 0，脚本直到 jq 解析失败
/// 才发现；`jcc --format text schema` 反过来仍输出 JSON。这里的断言锁住「会提示 / 不误报」两侧。</para>
/// </summary>
public sealed class FixedOutputContractTests {

    [Theory]
    [InlineData("tool", new[] { "--json" })]
    [InlineData("tool", new[] { "--format", "json" })]
    [InlineData("experience", new[] { "--output-format", "stream-json" })]
    [InlineData("slash_call", new[] { "--format", "ndjson" })]
    public void TextOnlyCommand_WithStructuredRequest_ShouldWarn(string command, string[] prefix) {
        var note = FixedOutputContract.DescribeIgnoredMode(command, prefix);

        note.Should().NotBeNull();
        note.Should().Contain("不生效");
    }

    [Fact]
    public void Schema_WithTextFormat_ShouldWarn() {
        var note = FixedOutputContract.DescribeIgnoredMode("schema", ["--format", "text"]);

        note.Should().NotBeNull();
        note.Should().Contain("固定输出 JSON");
    }

    [Theory]
    [InlineData("tool", new string[0])]
    [InlineData("schema", new[] { "--format", "json" })]
    [InlineData("schema", new[] { "--json" })]
    [InlineData("mcp_list", new[] { "--json" })]
    public void MatchingOrUnrelatedMode_ShouldStaySilent(string command, string[] prefix) {
        FixedOutputContract.DescribeIgnoredMode(command, prefix).Should().BeNull();
    }
}
