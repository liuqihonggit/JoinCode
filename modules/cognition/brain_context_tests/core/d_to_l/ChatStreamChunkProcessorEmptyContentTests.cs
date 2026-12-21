namespace Core.Context;

/// <summary>
/// BuildContentEvents 空串守卫回归（TASK331）：null 与空串同属「无内容」，
/// 空串 delta 曾产生 Text("")/Thinking("") 噪音事件并污染 CoT 累积。
/// </summary>
public sealed class ChatStreamChunkProcessorEmptyContentTests {
    private static ChatStreamChunkProcessor CreateProcessor() {
        var loopDetector = new OutputLoopDetector(minPatternLength: 5, checkInterval: 1, cooldownChars: 0, requiredRepeats: 3);
        return new ChatStreamChunkProcessor(loopDetector, new Mock<IChatUsageProcessor>().Object);
    }

    [Fact]
    public async Task ProcessChunk_EmptyTextContent_EmitsNoEvents() {
        await using var processor = CreateProcessor();
        var state = new IterationState();
        var chunk = new StreamEvent { Role = MessageRole.Assistant, Content = string.Empty, ModelId = "claude" };

        var result = processor.ProcessChunk(chunk, state);

        result.Events.Should().BeEmpty();
        state.FullResponse.Length.Should().Be(0);
    }

    [Fact]
    public async Task ProcessChunk_EmptyThinkingContent_EmitsNoEvents() {
        await using var processor = CreateProcessor();
        var state = new IterationState();
        var chunk = new StreamEvent {
            Role = MessageRole.Assistant,
            Content = string.Empty,
            ModelId = "claude",
            Metadata = new Dictionary<string, System.Text.Json.JsonElement> {
                ["thinking_content"] = System.Text.Json.JsonSerializer.SerializeToElement(true),
            },
        };

        var result = processor.ProcessChunk(chunk, state);

        result.Events.Should().BeEmpty();
        state.ThinkingResponse.Length.Should().Be(0);
    }
}
