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
    public void GetSplitArgs_KeyValueJson_ShouldNotSplitFieldValues() {
        var context = CreateContext("""{"name":"two words"}""");

        ChatCommandBase.GetSplitArgs(context).Should().Equal(["two words"], "键值参数的值不能被拆词");
    }
}
