namespace Abs.Tests.LLM.Execution;

/// <summary>
/// 工具错误格式化 — 用户不该看到 <c>{"type":"execution_failed","message":"...\r\n..."}</c>。
/// 真机回归（TASK231）：删除二阶段确认的拒绝正文在终端整段以 JSON 呈现，转义符糊满一屏。
/// </summary>
public class ToolErrorFormatterTests {
    [Fact]
    public void ExtractMessage_StructuredJson_ReturnsPlainMessage() {
        const string json = """
            {"type":"permission_denied","error_code":"PD001","tool":"bash","message":"文件删除操作已被阻止。\n请改用 Move-Item 归档","details":[],"suggestions":[],"retryable":false}
            """;

        var display = ToolErrorFormatter.ExtractMessage(json, isError: true);

        display.Should().Be("文件删除操作已被阻止。\n请改用 Move-Item 归档");
        display.Should().NotContain("\\r\\n").And.NotContain("\"type\"");
    }

    [Fact]
    public void ExtractMessage_StructuredJson_SuggestionNotInMessage_IsAppended() {
        const string json = """
            {"type":"permission_denied","message":"命令被拦截","suggestions":["改用 /status 查看凭据"]}
            """;

        var display = ToolErrorFormatter.ExtractMessage(json, isError: true);

        display.Should().Be("命令被拦截\n建议: 改用 /status 查看凭据");
    }

    [Fact]
    public void ExtractMessage_StructuredJson_SuggestionAlreadyInMessage_IsNotRepeated() {
        const string json = """
            {"type":"permission_required","message":"原样重发命令。\n按提示原样重发命令并附确认码","suggestions":["按提示原样重发命令并附确认码"]}
            """;

        var display = ToolErrorFormatter.ExtractMessage(json, isError: true);

        display.Should().Be("原样重发命令。\n按提示原样重发命令并附确认码");
        display.Should().NotContain("建议:");
    }

    [Fact]
    public void ExtractMessage_TaggedError_StillUnwrapped() {
        const string tagged = "<tool_use_error>Schema 校验失败: command 缺失</tool_use_error>";

        ToolErrorFormatter.ExtractMessage(tagged, isError: true)
            .Should().Be("Schema 校验失败: command 缺失");
    }

    /// <summary>QueryChunkFactory 会给失败结果加 "Error: " 传输前缀，解析前必须剥掉（真机就卡在这里）。</summary>
    [Fact]
    public void ExtractMessage_StructuredJsonWithTransportPrefix_ReturnsPlainMessage() {
        const string json = """Error: {"type":"permission_required","message":"命令未执行，目标仍在。\n确认码：#ABC123"}""";

        ToolErrorFormatter.ExtractMessage(json, isError: true)
            .Should().Be("命令未执行，目标仍在。\n确认码：#ABC123");
    }

    [Theory]
    [InlineData("普通文本错误")]
    [InlineData("{不是合法 JSON")]
    [InlineData("{\"type\":\"execution_failed\"}")]
    public void ExtractMessage_UnrecognizedShape_ReturnsRawText(string raw) {
        ToolErrorFormatter.ExtractMessage(raw, isError: true).Should().Be(raw);
    }

    [Fact]
    public void ExtractMessage_NonError_ReturnsRawText() {
        const string json = """{"type":"permission_denied","message":"不该在成功结果里被解析"}""";

        ToolErrorFormatter.ExtractMessage(json, isError: false).Should().Be(json);
    }
}