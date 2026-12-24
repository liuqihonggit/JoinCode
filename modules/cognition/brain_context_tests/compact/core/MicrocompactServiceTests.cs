namespace Brain.Tests.Context.Compact;

/// <summary>
/// MicrocompactService 单元测试 — 对齐 TS microCompact.ts
/// 验证工具结果清除逻辑、COMPACTABLE_TOOLS 过滤、keepRecent 保留策略
/// </summary>
public sealed class MicrocompactServiceTests {
    [Fact]
    public async Task CompactMessages_ClearsOldToolResults() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            CreateAssistantToolCallMessage(ToolCallId.From("call_1"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_1"), new string('x', 1000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_2"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_2"), new string('y', 1000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_3"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_3"), new string('z', 1000)),
        };

        var result = service.CompactMessages(messages, keepRecent: 1);

        result.WasCompacted.Should().BeTrue();
        result.ToolsCleared.Should().Be(2);
        // 最近的 call_3 保留，call_1 和 call_2 被清除
        var clearedMsgs = result.Messages.Where(m => m.Content == ContentReplacementConstants.ToolResultClearedMessage).ToList();
        clearedMsgs.Should().HaveCount(2);
        // call_3 保留原始内容
        var keptMsg = result.Messages.FirstOrDefault(m => m.Role == MessageRole.Tool && m.Content?.Contains('z') == true);
        keptMsg.Should().NotBeNull();
    }

    [Fact]
    public async Task CompactMessages_OnlyCompactsCompactableTools() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            CreateAssistantToolCallMessage(ToolCallId.From("call_1"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_1"), new string('x', 1000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_2"), "UnknownTool"),
            CreateToolResultMessage(ToolCallId.From("call_2"), new string('y', 1000)),
        };

        var result = service.CompactMessages(messages, keepRecent: 1);

        // 只有 Bash 是 compactable，UnknownTool 不在列表中
        // call_1 是唯一的 compactable ID，keepRecent=1 保留它，所以没有清除
        result.WasCompacted.Should().BeFalse();
    }

    [Fact]
    public async Task CompactMessages_SkipsAlreadyClearedResults() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            CreateAssistantToolCallMessage(ToolCallId.From("call_1"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_1"), ContentReplacementConstants.ToolResultClearedMessage),
            CreateAssistantToolCallMessage(ToolCallId.From("call_2"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_2"), new string('y', 1000)),
        };

        var result = service.CompactMessages(messages, keepRecent: 1);

        // call_1 已清除，call_2 保留（keepRecent=1），无新清除
        result.WasCompacted.Should().BeFalse();
    }

    [Fact]
    public async Task CompactMessages_NoCompactableTools_ReturnsUnchanged() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            new(MessageRole.User, "hello"),
            new(MessageRole.Assistant, "hi"),
        };

        var result = service.CompactMessages(messages);

        result.WasCompacted.Should().BeFalse();
        result.Messages.Should().BeSameAs(messages);
    }

    [Fact]
    public async Task CompactMessages_UsesToolCallsMetadata() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        // 使用 ChatService 实际存储格式: Metadata["ToolCalls"] = [{Id, Name, Arguments}]
        var toolCalls = new List<Dictionary<string, JsonElement>>
        {
            new()
            {
                ["Id"] = JsonSerializer.SerializeToElement("call_1"),
                ["Name"] = JsonSerializer.SerializeToElement("grep"),
                ["Arguments"] = JsonSerializer.SerializeToElement("{}"),
            }
        };
        var assistantMetadata = new Dictionary<string, JsonElement> {
            ["ToolCalls"] = JsonSerializer.SerializeToElement(toolCalls, TestJsonContext.Default.ListDictionaryStringJsonElement),
        };
        var messages = new List<ApiMessage>
        {
            new(MessageRole.Assistant, null, assistantMetadata),
            CreateToolResultMessage(ToolCallId.From("call_1"), new string('x', 1000)),
        };

        var result = service.CompactMessages(messages, keepRecent: 0);

        // keepRecent=0 但 Math.Max(1, 0) = 1，所以 call_1 保留
        result.WasCompacted.Should().BeFalse();
    }

    [Fact]
    public async Task CompactMessages_CustomCompactableToolNames() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var customTools = new HashSet<string> { "MyCustomTool" };
        var messages = new List<ApiMessage>
        {
            CreateAssistantToolCallMessage(ToolCallId.From("call_1"), "MyCustomTool"),
            CreateToolResultMessage(ToolCallId.From("call_1"), new string('x', 1000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_2"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_2"), new string('y', 1000)),
        };

        var result = service.CompactMessages(messages, compactableToolNames: customTools, keepRecent: 0);

        // 只有 MyCustomTool 是 compactable，Bash 不在自定义列表中
        // call_1 保留（keepRecent=1），无清除
        result.WasCompacted.Should().BeFalse();
    }

    [Fact]
    public async Task TimeBasedCompact_ReturnsNull_WhenNoTimestamp() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            new(MessageRole.Assistant, "hello"), // 无 timestamp
        };

        var compacted = service.TryGetTimeBasedCompact(messages, out var result);

        compacted.Should().BeFalse();
        result.Should().BeNull();
    }

    [Fact]
    public async Task TimeBasedCompact_ReturnsNull_WhenGapTooSmall() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var metadata = new Dictionary<string, JsonElement> {
            ["timestamp"] = JsonSerializer.SerializeToElement(DateTime.UtcNow.ToString("O")),
        };
        var messages = new List<ApiMessage>
        {
            new(MessageRole.Assistant, "hello", metadata),
        };

        var compacted = service.TryGetTimeBasedCompact(messages, out var result, gapThresholdMinutes: 60);

        compacted.Should().BeFalse();
        result.Should().BeNull();
    }

    [Fact]
    public async Task EstimateMessageTokens_ReturnsNonZero() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            new(MessageRole.User, "hello world"),
        };

        var tokens = service.EstimateMessageTokens(messages);

        tokens.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task EstimateMessageTokens_IncludesContentBlocks() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var contentBlocks = new List<ToolContent>
        {
            new() { Type = ToolContentType.Image, Data = "base64data", MimeType = "image/png" },
            new() { Type = ToolContentType.Text, Text = "some text" },
        };
        var messages = new List<ApiMessage>
        {
            new() { Role = MessageRole.User, Content = "hello", ContentBlocks = contentBlocks },
        };

        var tokens = service.EstimateMessageTokens(messages);

        // image 固定 2000 tokens + text + "hello"
        tokens.Should().BeGreaterThan(2000);
    }

    [Fact]
    public async Task EstimateMessageTokens_IncludesToolUseBlocks() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            CreateAssistantToolCallMessage(ToolCallId.From("call_1"), "bash"),
        };

        var tokens = service.EstimateMessageTokens(messages);

        // tool_use name "bash" + 空参数估算
        tokens.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task CompactMessages_EmptyList_ReturnsUnchanged() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>();

        var result = service.CompactMessages(messages);

        result.WasCompacted.Should().BeFalse();
        result.Messages.Should().BeSameAs(messages);
    }

    [Fact]
    public async Task CompactMessages_MultipleToolResultsInSequence() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var messages = new List<ApiMessage>
        {
            CreateAssistantToolCallMessage(ToolCallId.From("call_1"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_1"), new string('x', 1000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_2"), "grep"),
            CreateToolResultMessage(ToolCallId.From("call_2"), new string('y', 1000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_3"), "read"),
            CreateToolResultMessage(ToolCallId.From("call_3"), new string('z', 1000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_4"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_4"), new string('w', 1000)),
        };

        var result = service.CompactMessages(messages, keepRecent: 2);

        result.WasCompacted.Should().BeTrue();
        result.ToolsCleared.Should().Be(2);
        // call_3 和 call_4 保留，call_1 和 call_2 被清除
        var clearedMsgs = result.Messages.Where(m => m.Content == ContentReplacementConstants.ToolResultClearedMessage).ToList();
        clearedMsgs.Should().HaveCount(2);
    }

    [Fact]
    public async Task TimeBasedCompact_ActuallyClears_WhenGapExceeded() {
        await using var service = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var oldTimestamp = DateTime.UtcNow.AddMinutes(-120).ToString("O");
        var assistantMetadata = new Dictionary<string, JsonElement> {
            ["timestamp"] = JsonSerializer.SerializeToElement(oldTimestamp),
        };
        var messages = new List<ApiMessage>
        {
            CreateAssistantToolCallMessage(ToolCallId.From("call_1"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_1"), new string('x', 5000)),
            CreateAssistantToolCallMessage(ToolCallId.From("call_2"), "bash"),
            CreateToolResultMessage(ToolCallId.From("call_2"), new string('y', 5000)),
            // 最后一条 assistant 消息带旧时间戳
            new(MessageRole.Assistant, "done", assistantMetadata),
        };

        var compacted = service.TryGetTimeBasedCompact(messages, out var result, gapThresholdMinutes: 60, keepRecent: 1);

        compacted.Should().BeTrue();
        var actual = result ?? throw new InvalidOperationException("应触发时间间隔微压缩");
        actual.ToolsCleared.Should().Be(1);
        actual.TokensSaved.Should().BeGreaterThan(0);
    }

    /// <summary>
    /// 创建 Assistant 工具调用消息 — 使用简化的 Metadata 格式
    /// </summary>
    private static ApiMessage CreateAssistantToolCallMessage(ToolCallId toolCallId, string toolName) {
        var toolCalls = new List<Dictionary<string, JsonElement>>
        {
            new()
            {
                ["Id"] = JsonSerializer.SerializeToElement(toolCallId),
                ["Name"] = JsonSerializer.SerializeToElement(toolName),
                ["Arguments"] = JsonSerializer.SerializeToElement("{}"),
            }
        };
        var metadata = new Dictionary<string, JsonElement> {
            ["ToolCalls"] = JsonSerializer.SerializeToElement(toolCalls, TestJsonContext.Default.ListDictionaryStringJsonElement),
        };
        return new ApiMessage(MessageRole.Assistant, null, metadata);
    }

    /// <summary>
    /// 创建 Tool 结果消息 — 对齐 ChatService 存储格式 Metadata["ToolCallId"]
    /// </summary>
    private static ApiMessage CreateToolResultMessage(ToolCallId toolCallId, string content) {
        var metadata = new Dictionary<string, JsonElement> {
            ["ToolCallId"] = JsonSerializer.SerializeToElement(toolCallId),
        };
        return new ApiMessage(MessageRole.Tool, content, metadata);
    }
}

[JsonSerializable(typeof(List<Dictionary<string, JsonElement>>))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, GenerationMode = JsonSourceGenerationMode.Default)]
internal sealed partial class TestJsonContext : JsonSerializerContext;