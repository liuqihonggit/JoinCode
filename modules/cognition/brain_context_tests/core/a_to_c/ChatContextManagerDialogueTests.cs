namespace Core.Tests.Context;

/// <summary>
/// ChatContextManager.GetDialogueMessagesAsync — 纯对话消息（不含系统提示词），索引与撤回/截断同口径。
/// </summary>
public sealed class ChatContextManagerDialogueTests {
    private static ChatContextManager CreateSut() =>
        new(new Mock<IStateService>().Object, NullLogger<ChatContextManager>.Instance);

    [Fact]
    public async Task GetDialogueMessagesAsync_ReturnsDialogueOnlyWithoutSystemPrompt() {
        await using var sut = CreateSut();
        await sut.UpdateSystemPromptAsync("静态系统提示").ConfigureAwait(true);
        await sut.AddDynamicSystemMessageAsync("动态系统提示").ConfigureAwait(true);
        await sut.AddUserMessageAsync("用户消息1").ConfigureAwait(true);
        await sut.AddAssistantMessageAsync("助手回复1").ConfigureAwait(true);

        var dialogue = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        var assembled = await sut.GetMessageListAsync().ConfigureAwait(true);

        dialogue.Select(m => m.Content).Should().Equal("用户消息1", "助手回复1");
        assembled.Count.Should().BeGreaterThan(dialogue.Count, "组装视图含系统提示词，纯对话视图不含");
    }

    [Fact]
    public async Task GetDialogueMessagesAsync_ReturnsSnapshot_UnaffectedByLaterRewind() {
        await using var sut = CreateSut();
        await sut.AddUserMessageAsync("用户消息1").ConfigureAwait(true);
        await sut.AddAssistantMessageAsync("助手回复1").ConfigureAwait(true);

        var snapshot = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        await sut.RewindToMessageIndexAsync(1).ConfigureAwait(true);
        await sut.ClearMessagesAsync().ConfigureAwait(true);

        snapshot.Select(m => m.Content).Should().Equal("用户消息1", "助手回复1");
        (await sut.GetDialogueMessagesAsync().ConfigureAwait(true)).Should().BeEmpty();
    }

    [Fact]
    public async Task GetDialogueMessagesAsync_TracksRewindAndClear() {
        await using var sut = CreateSut();
        await sut.AddUserMessageAsync("用户消息1").ConfigureAwait(true);
        await sut.AddAssistantMessageAsync("助手回复1").ConfigureAwait(true);
        await sut.AddUserMessageAsync("用户消息2").ConfigureAwait(true);

        var rewound = await sut.RewindToMessageIndexAsync(2).ConfigureAwait(true);
        rewound.Success.Should().BeTrue();
        var afterRewind = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        afterRewind.Select(m => m.Content).Should().Equal("用户消息1", "助手回复1");

        await sut.ClearMessagesAsync().ConfigureAwait(true);
        var afterClear = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        afterClear.Should().BeEmpty();
    }
}
