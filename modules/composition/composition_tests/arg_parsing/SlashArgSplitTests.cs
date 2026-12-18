namespace Composition.Tests.Commands;

/// <summary>
/// 斜杠命令参数拆分测试 — slash_call 的裸文本会包成 {"args":"&lt;整串&gt;"}。
/// <para>多段命令（如 /tasks detail 9999）必须把它再拆成词，否则整串被当成子命令，
/// 真实表现是「未知操作: detail 9999」。</para>
/// </summary>
[Collection("command-output")]
public sealed class SlashArgSplitTests {
    private static ChatCommandContext CreateContext(string arguments) {
        return CommandTestHarness.CreateContext(CommandTestHarness.CreateServices(), arguments: arguments);
    }

    [Fact]
    public void GetSplitArgs_RawTextWithMultipleWords_ShouldSplitIntoWords() {
        var context = CreateContext("""{"args":"detail 9999"}""");

        ChatCommandBase.GetSplitArgs(context).Should().Equal("detail", "9999");
    }

    [Fact]
    public void GetSplitArgs_RawTextWithSingleWord_ShouldKeepOneToken() {
        var context = CreateContext("""{"args":"list"}""");

        ChatCommandBase.GetSplitArgs(context).Should().Equal("list");
    }

    [Fact]
    public void GetNormalizedArgs_RawText_ShouldRestoreWholeText() {
        var context = CreateContext("""{"args":"detail 9999"}""");

        ChatCommandBase.GetNormalizedArgs(context).Should().Be("detail 9999", "整串取参的命令仍需拿到完整文本");
    }

    [Fact]
    public void GetNormalizedArgs_QuotedWholeText_ShouldStripShellQuotes() {
        var context = CreateContext("""{"args":"\"quoted value\""}""");

        ChatCommandBase.GetNormalizedArgs(context).Should().Be("quoted value",
            "外层引号是 shell 风格分隔符，不应留在参数值里导致 /effort、/resume 等误判");
    }

    [Fact]
    public void GetNormalizedArgs_SingleQuotedWholeText_ShouldStripShellQuotes() {
        var context = CreateContext("""{"args":"'high'"}""");

        ChatCommandBase.GetNormalizedArgs(context).Should().Be("high");
    }

    [Fact]
    public void GetNormalizedArgs_TwoSeparatelyQuotedTokens_ShouldNotMangleBoundary() {
        var context = CreateContext("\"set\" \"openai\"");

        ChatCommandBase.GetNormalizedArgs(context).Should().Be("\"set\" \"openai\"",
            "两个独立带引号参数的首尾引号不是同一对外层引号，不能被合并剥离");
    }

    [Fact]
    public void GetSplitArgs_QuotedTokens_ShouldStripShellQuotes() {
        var context = CreateContext("""{"args":"\"list\" \"0.7\""}""");

        ChatCommandBase.GetSplitArgs(context).Should().Equal(["list", "0.7"],
            "分段参数命令（/model、/session、/sampling 等）也应把引号当分隔符而非取值内容");
    }

    [Fact]
    public void GetSplitArgs_KeyValueJson_ShouldNotSplitFieldValues() {
        var context = CreateContext("""{"name":"two words"}""");

        ChatCommandBase.GetSplitArgs(context).Should().Equal(["two words"], "键值参数的值不能被拆词");
    }

    [Fact]
    public void FormatUserError_StripsInternalStagePrefix() {
        var ex = new InvalidOperationException("[Hub.StreamingChatCompletion] HTTP 400: 凭据已被上游拒绝");

        ChatCommandBase.FormatUserError(ex).Should().Be("HTTP 400: 凭据已被上游拒绝",
            "用户报障时不应看到内部阶段标签");
    }

    [Fact]
    public void FormatUserError_StripsRepeatedStagePrefixesButKeepsBusinessCode() {
        var ex = new InvalidOperationException("[LLM.Anthropic.StreamingChatCompletion] [BRN010] 执行计划失败");

        ChatCommandBase.FormatUserError(ex).Should().Be("[BRN010] 执行计划失败",
            "业务错误码是用户可行动的定位信息，必须保留");
    }

    [Theory]
    [InlineData("[BRN010] 执行计划失败")]
    [InlineData("[CMP123] 编译失败")]
    [InlineData("[INF001] 操作超时")]
    [InlineData("[APP002] 状态异常")]
    [InlineData("普通错误消息")]
    public void FormatUserError_PreservesNonStageText(string message) {
        ChatCommandBase.FormatUserError(new InvalidOperationException(message)).Should().Be(message);
    }

    [Fact]
    public async Task HandleError_RendersSanitizedMessage() {
        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => {
            ChatCommandBase.HandleError("侧边提问",
                new InvalidOperationException("[Hub.StreamingChatCompletion] HTTP 401: 凭据无效"));
            return Task.FromResult(ChatCommandResult.Continue());
        });

        output.Should().Contain("侧边提问失败: HTTP 401: 凭据无效");
        output.Should().NotContain("Hub.StreamingChatCompletion");
    }
}
