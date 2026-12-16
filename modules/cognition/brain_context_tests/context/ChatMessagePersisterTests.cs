namespace Core.Tests.Context;

/// <summary>
/// ChatMessagePersister — 临时投影判定（后台摘要 / 感知摘要不落库，ADR 0198 / ADR 0217）。
/// </summary>
public sealed class ChatMessagePersisterTests {
    [Theory]
    [InlineData("<background-status>\n后台还有 1 项在跑", true)]
    [InlineData("<perception>\n[必达] 钩子失败", true)]
    [InlineData("普通用户消息", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTransientProjection_RecognizesOnlyProjectionTags(string? content, bool expected) {
        ChatMessagePersister.IsTransientProjection(content).Should().Be(expected);
    }
}