namespace Core.Context;

/// <summary>
/// SummarizeHistoryUpToHandler — 概括到此切窗：摘要消息 + 边界后保留消息原样回放；摘要为空只回放（回滚路径）。
/// </summary>
public sealed class SummarizeHistoryUpToHandlerTests {
    private static ChatContextManager CreateSut() =>
        new(new Mock<IStateService>().Object, NullLogger<ChatContextManager>.Instance);

    private static async Task<ChatContextManager> BuildMultiTurnContextAsync() {
        var sut = CreateSut();
        await sut.UpdateSystemPromptAsync("系统提示").ConfigureAwait(true);
        await sut.AddUserMessageAsync("用户消息1").ConfigureAwait(true);
        await sut.AddAssistantMessageAsync("助手回复1").ConfigureAwait(true);
        await sut.AddUserMessageAsync("用户消息2").ConfigureAwait(true);
        await sut.AddAssistantMessageAsync("助手回复2").ConfigureAwait(true);
        return sut;
    }

    [Fact]
    public void Operation_IsSummarizeHistoryUpTo() {
        new SummarizeHistoryUpToHandler().Operation.Should().Be(ChatAdminOperation.SummarizeHistoryUpTo);
    }

    [Fact]
    public async Task Execute_WithSummaryAndTail_ReplacesPrefixWithSummaryAndKeepsTail() {
        await using var sut = await BuildMultiTurnContextAsync().ConfigureAwait(true);
        var dialogue = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        dialogue.Should().HaveCount(4);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.SummarizeHistoryUpTo,
            ContextManager = sut,
            Summary = "前两条摘要",
            PreservedMessages = dialogue.Skip(2).ToList(),
        };

        await new SummarizeHistoryUpToHandler().ExecuteAsync(context, CancellationToken.None).ConfigureAwait(true);

        context.Error.Should().BeNull();
        var after = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        after.Should().HaveCount(3);
        after[0].Role.Should().Be(MessageRole.User);
        after[0].Content.Should().Be("[对话摘要（到此为止）]\n前两条摘要");
        after[0].Metadata.Should().ContainKey("isCompactSummary");
        after.Skip(1).Select(m => m.Content).Should().Equal("用户消息2", "助手回复2");
        var canonical = await sut.GetCanonicalMessageListAsync().ConfigureAwait(true);
        canonical.Should().Contain(m => m.Role == MessageRole.System && m.Content == "系统提示", "切窗不丢系统提示词");
    }

    [Fact]
    public async Task Execute_NullSummary_ReplaysPreservedMessagesWithoutSummary() {
        await using var sut = await BuildMultiTurnContextAsync().ConfigureAwait(true);
        var dialogue = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.SummarizeHistoryUpTo,
            ContextManager = sut,
            Summary = null,
            PreservedMessages = dialogue,
        };

        await new SummarizeHistoryUpToHandler().ExecuteAsync(context, CancellationToken.None).ConfigureAwait(true);

        context.Error.Should().BeNull();
        var after = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        after.Select(m => m.Content).Should().Equal("用户消息1", "助手回复1", "用户消息2", "助手回复2");
        after.Should().NotContain(m => m.Metadata.ContainsKey("isCompactSummary"));
    }

    [Fact]
    public async Task Execute_EmptyTail_KeepsOnlySummaryMessage() {
        await using var sut = await BuildMultiTurnContextAsync().ConfigureAwait(true);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.SummarizeHistoryUpTo,
            ContextManager = sut,
            Summary = "全量摘要",
            PreservedMessages = [],
        };

        await new SummarizeHistoryUpToHandler().ExecuteAsync(context, CancellationToken.None).ConfigureAwait(true);

        context.Error.Should().BeNull();
        var after = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        after.Should().ContainSingle();
        after[0].Content.Should().Be("[对话摘要（到此为止）]\n全量摘要");
    }

    [Fact]
    public async Task Execute_PreservesToolCallAndToolResultMetadataInTail() {
        await using var sut = CreateSut();
        await sut.AddUserMessageAsync("查一下目录").ConfigureAwait(true);
        var callMetadata = new Dictionary<string, JsonElement> { ["tool_calls"] = JsonElementHelper.FromString("call-1") };
        await sut.AddAssistantToolCallMessageAsync(null, callMetadata).ConfigureAwait(true);
        var resultMetadata = new Dictionary<string, JsonElement> { ["tool_call_id"] = JsonElementHelper.FromString("call-1") };
        await sut.AddToolResultMessageAsync("目录内容", resultMetadata).ConfigureAwait(true);
        var dialogue = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        var context = new ChatAdminContext {
            Operation = ChatAdminOperation.SummarizeHistoryUpTo,
            ContextManager = sut,
            Summary = "概括首条",
            PreservedMessages = dialogue.Skip(1).ToList(),
        };

        await new SummarizeHistoryUpToHandler().ExecuteAsync(context, CancellationToken.None).ConfigureAwait(true);

        context.Error.Should().BeNull();
        var after = await sut.GetDialogueMessagesAsync().ConfigureAwait(true);
        after.Should().HaveCount(3);
        after[1].Role.Should().Be(MessageRole.Assistant);
        after[1].Metadata["tool_calls"].GetString().Should().Be("call-1");
        after[2].Role.Should().Be(MessageRole.Tool);
        after[2].Metadata["tool_call_id"].GetString().Should().Be("call-1");
        after[2].Content.Should().Be("目录内容");
    }
}
