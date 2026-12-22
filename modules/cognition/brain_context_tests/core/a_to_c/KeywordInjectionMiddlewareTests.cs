namespace Core.Tests.Context;

/// <summary>
/// KeywordInjectionMiddleware 回归测试 — 关键词匹配必须只看用户原文，不能把系统追加的
/// system-reminder 文案当作用户输入（其含「诉求/目标」等词，会误触发 IntentGoalWish）。
/// </summary>
public class KeywordInjectionMiddlewareTests {
    private static readonly MiddlewareDelegate<PreprocessContext> NoopNext =
        static (_, _) => Task.CompletedTask;

    [Fact]
    public async Task InvokeAsync_AppendedSystemReminder_DoesNotTriggerKeywordInjection() {
        var reminderManager = new Mock<ISystemReminderManager>();
        var dynamicKeywords = new Mock<IDynamicKeywordConfigService>();
        dynamicKeywords.Setup(d => d.TryMatch(It.IsAny<string>())).Returns((DynamicKeywordMatchResult?)null);
        var fs = new Mock<IFileSystem>();
        await using var sut = new KeywordInjectionMiddleware(reminderManager.Object, dynamicKeywords.Object, fs.Object);
        var input = "你好\n\n<system-reminder>\n重要提示：洞悉用户诉求——不要服务于指令，服务指令背后的诉求，围绕用户诉求作为目标驱动开发。\n</system-reminder>";

        await sut.InvokeAsync(new PreprocessContext { Message = input }, NoopNext, CancellationToken.None).ConfigureAwait(true);

        dynamicKeywords.Verify(d => d.TryMatch("你好"), Times.Once);
        reminderManager.Verify(
            m => m.AddReminderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
