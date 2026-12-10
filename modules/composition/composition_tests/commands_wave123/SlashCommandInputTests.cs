namespace Composition.Tests.Commands;

/// <summary>
/// 斜杠命令输入判定 — 回归：/help 声明的 "?" 别名曾因宿主只认 "/" 开头而失效（被当普通消息发给模型）。
/// </summary>
public sealed class SlashCommandInputTests {
    [Theory]
    [InlineData("/help", true)]
    [InlineData("  /status", true)]
    [InlineData("?", true)]
    [InlineData("  ?", true)]
    [InlineData("? 附加参数", true)]
    [InlineData("hello", false)]
    [InlineData("what?", false)]
    [InlineData("", false)]
    public void IsCommandInput_Classifies(string input, bool expected) {
        SlashCommandInput.IsCommandInput(input).Should().Be(expected);
    }
}
