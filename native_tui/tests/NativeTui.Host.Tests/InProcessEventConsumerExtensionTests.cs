namespace NativeTui.Host.Tests;

/// <summary>
/// InProcessEventConsumer 新增投影测试 — 与 engine BridgeEventConsumerExtensionTests 逐行为镜像
///（唯一差异：stdout JSON 行 → 内存 BridgeEvent record）：
/// 工具结果原始输出投影（单行零变化 / 多行折叠 / 基准特例 4 行全显 / 超长预截断防 64MB）+
/// OnDone 用量汇总发射（token_usage 紧随 assistant_message；usage null 不发；空文本回合不丢汇总）。
/// </summary>
public sealed class InProcessEventConsumerExtensionTests
{
    /// <summary>多行结果（5 行）— RawOutput 全文携带 + HiddenLines = 2（折叠隐藏行数权威投影）。</summary>
    [Fact]
    public void OnToolEnd_MultiLineResult_CarriesRawOutputAndHiddenLines()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnToolEnd("Bash", "line1\nline2\nline3\nline4\nline5", ToolCallId.From("call-1"), isError: false, patch: null);

        var result = Assert.IsType<BridgeEvent.ToolResult>(Assert.Single(consumer.DrainEvents()));
        Assert.Equal("line1\nline2\nline3\nline4\nline5", result.Summary);
        Assert.Equal("line1\nline2\nline3\nline4\nline5", result.RawOutput);
        Assert.Equal(2, result.HiddenLines);
    }

    /// <summary>TASK069-M2/M5 — 工具失败标记结构化下发（此前只折成摘要文本前缀，TUI 无法给圆点上色）。</summary>
    [Fact]
    public void OnToolEnd_ErrorFlag_CarriesStructuredIsError()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnToolEnd("Bash", "boom", ToolCallId.From("call-1"), isError: true, patch: null);

        var result = Assert.IsType<BridgeEvent.ToolResult>(Assert.Single(consumer.DrainEvents()));
        Assert.True(result.IsError);
    }

    /// <summary>成功结果 IsError 保持 false（旧 JSON 零变化）。</summary>
    [Fact]
    public void OnToolEnd_SuccessFlag_LeavesIsErrorFalse()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnToolEnd("Bash", "ok", ToolCallId.From("call-1"), isError: false, patch: null);

        var result = Assert.IsType<BridgeEvent.ToolResult>(Assert.Single(consumer.DrainEvents()));
        Assert.False(result.IsError);
    }

    /// <summary>单行结果 — RawOutput 不投影（summary 已表达）、HiddenLines 0（旧事件形态零变化）。</summary>
    [Fact]
    public void OnToolEnd_SingleLineResult_OmitsRawOutput()
    {
        var consumer = new InProcessEventConsumer();
        consumer.OnToolEnd("Read", "41 lines", ToolCallId.From("call-1"), isError: false, patch: null);

        var result = Assert.IsType<BridgeEvent.ToolResult>(Assert.Single(consumer.DrainEvents()));
        Assert.Equal("41 lines", result.Summary);
        Assert.Null(result.RawOutput);
        Assert.Equal(0, result.HiddenLines);
    }

    /// <summary>4 行结果 — 基准特例（折叠外仅多 1 行 → 全显）：RawOutput 全文 + HiddenLines 0。</summary>
    [Fact]
    public void OnToolEnd_FourLineResult_AllShownNoHidden()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnToolEnd("Bash", "a\nb\nc\nd", ToolCallId.From("call-1"), isError: false, patch: null);

        var result = Assert.IsType<BridgeEvent.ToolResult>(Assert.Single(consumer.DrainEvents()));
        Assert.Equal("a\nb\nc\nd", result.RawOutput);
        Assert.Equal(0, result.HiddenLines);
    }

    /// <summary>TASK146 — 常见 read 输出（40 行/约 2.4KB，超旧 960 字符渲染前缀预算）：RawOutput 必须保全文，
    /// 点击原地展开才能看到更多行（旧行为截到 960 → 展开零新增行 = 数据丢失）。</summary>
    [Fact]
    public void OnToolEnd_ReadOutputBeyondLegacyRenderBudget_KeepsFullRawOutput()
    {
        var consumer = new InProcessEventConsumer();
        var text = string.Join("\n", Enumerable.Range(0, 40).Select(static i => $"line {i} " + new string('x', 50)));

        consumer.OnToolEnd("Read", text, ToolCallId.From("call-1"), isError: false, patch: null);

        var result = Assert.IsType<BridgeEvent.ToolResult>(Assert.Single(consumer.DrainEvents()));
        Assert.Equal(text, result.RawOutput);
        Assert.Equal(37, result.HiddenLines);
    }

    /// <summary>超长多行结果（约 122KB）— 预截断防 64MB：RawOutput 截至 64K 上限 + 尾部截断注记，
    /// HiddenLines = 存量内容行数 − 3（展开可达行数口径）。</summary>
    [Fact]
    public void OnToolEnd_HugeMultiLineResult_PreTruncatedToLimit()
    {
        var consumer = new InProcessEventConsumer();
        var hugeResult = string.Join("\n", Enumerable.Range(0, 2000).Select(static _ => new string('x', 60)));

        consumer.OnToolEnd("Bash", hugeResult, ToolCallId.From("call-1"), isError: false, patch: null);

        var result = Assert.IsType<BridgeEvent.ToolResult>(Assert.Single(consumer.DrainEvents()));
        Assert.NotNull(result.RawOutput);
        Assert.StartsWith(hugeResult[..(64 * 1024)], result.RawOutput);
        Assert.EndsWith("已截断)", result.RawOutput);
        var storedLines = 1 + result.RawOutput.AsSpan().Count('\n');
        Assert.Equal(storedLines - 3, result.HiddenLines);
    }

    /// <summary>OnDone 带 usage — assistant_message 之后发 TokenUsage（回合收尾汇总行序，与 bridge 侧镜像）。</summary>
    [Fact]
    public void OnDone_WithUsage_EmitsTokenUsageAfterAssistantMessage()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnText("hi");
        consumer.OnDone(usage: new TokenUsage(100, 50), modelId: "m");

        var events = consumer.DrainEvents();
        Assert.Equal(3, events.Count);
        Assert.IsType<BridgeEvent.TokenDelta>(events[0]);
        Assert.IsType<BridgeEvent.AssistantMessage>(events[1]);
        var usage = Assert.IsType<BridgeEvent.TokenUsage>(events[2]);
        Assert.Equal(100L, usage.InputTokens);
        Assert.Equal(50L, usage.OutputTokens);
        Assert.Null(usage.ContextTokens);
        Assert.Null(usage.ContextLimitTokens);
    }

    /// <summary>OnDone 无 usage — 不发 TokenUsage（无数据不噪音）。</summary>
    [Fact]
    public void OnDone_WithoutUsage_OmitsTokenUsage()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnText("hi");
        consumer.OnDone(usage: null, modelId: null);

        var events = consumer.DrainEvents();
        Assert.Equal(2, events.Count);
        Assert.DoesNotContain(events, e => e is BridgeEvent.TokenUsage);
    }

    /// <summary>OnDone 无正文带 usage — 仍发 TokenUsage（纯工具回合的用量汇总不丢）。</summary>
    [Fact]
    public void OnDone_EmptyTextWithUsage_StillEmitsTokenUsage()    {
        var consumer = new InProcessEventConsumer();

        consumer.OnDone(usage: new TokenUsage(7, 3), modelId: null);

        var usage = Assert.IsType<BridgeEvent.TokenUsage>(Assert.Single(consumer.DrainEvents()));
        Assert.Equal(7L, usage.InputTokens);
        Assert.Equal(3L, usage.OutputTokens);
    }

    /// <summary>工具进度映射（TASK065 P3 — 与 engine BridgeEventConsumerExtensionTests 逐行为镜像）
    /// — OnToolProgress → ToolProgress 内存事件（progressType 透传；多行 message 保真 —
    /// Bash 执行中输出快照，队列 FIFO 保序）。</summary>
    [Fact]
    public void OnToolProgress_EnqueuesToolProgressEvent()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnToolProgress("Bash", "bash_progress", "line1\nline2");

        var progress = Assert.IsType<BridgeEvent.ToolProgress>(Assert.Single(consumer.DrainEvents()));
        Assert.Equal("Bash", progress.ToolName);
        Assert.Equal("bash_progress", progress.ProgressType);
        Assert.Equal("line1\nline2", progress.Message);
    }

    /// <summary>工具进度 null message — 空串投影（与 bridge 形态逐行为镜像 — 事件形状恒定）。</summary>
    [Fact]
    public void OnToolProgress_NullMessage_ProjectsEmptyString()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnToolProgress("Bash", "bash_progress", null);

        var progress = Assert.IsType<BridgeEvent.ToolProgress>(Assert.Single(consumer.DrainEvents()));
        Assert.Equal(string.Empty, progress.Message);
    }

    /// <summary>工具执行序列事件序（TASK065 P3）— OnToolStart → OnToolProgress → OnToolEnd
    /// 产出 ToolCall → ToolProgress → ToolResult 队列序（流式项建项/替换时序的数据源契约）。</summary>
    [Fact]
    public void OnToolSequence_ProgressFlowsBetweenCallAndResult()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnToolStart("Bash", ToolCallId.From("call-1"), "{\"command\":\"ls\"}");
        consumer.OnToolProgress("Bash", "bash_progress", "file.txt");
        consumer.OnToolEnd("Bash", "1 file", ToolCallId.From("call-1"), isError: false, patch: null);

        var events = consumer.DrainEvents();
        Assert.Equal(3, events.Count);
        Assert.IsType<BridgeEvent.ToolCall>(events[0]);
        Assert.IsType<BridgeEvent.ToolProgress>(events[1]);
        Assert.IsType<BridgeEvent.ToolResult>(events[2]);
    }

    /// <summary>TASK069 #18 — 脱敏思考：发 thinking_started，OnDone 的 AssistantMessage 带
    /// ThinkingRedacted 标记且无 CoT 文本（对齐基准 AssistantRedactedThinkingMessage 存根）。</summary>
    [Fact]
    public void OnThinkingRedacted_FlagsAssistantMessage()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnThinkingRedacted();
        consumer.OnText("answer");
        consumer.OnDone(usage: null, modelId: null);

        var events = consumer.DrainEvents();
        Assert.IsType<BridgeEvent.ThinkingStarted>(events[0]);
        var assistant = Assert.IsType<BridgeEvent.AssistantMessage>(events[^1]);
        Assert.True(assistant.ThinkingRedacted);
        Assert.Null(assistant.ThinkingContent);
    }

    /// <summary>正常思考不带脱敏标记（默认 false — 旧行为零变化）。</summary>
    [Fact]
    public void OnThinking_Normal_LeavesRedactedFalse()
    {
        var consumer = new InProcessEventConsumer();

        consumer.OnThinking("real cot");
        consumer.OnText("answer");
        consumer.OnDone(usage: null, modelId: null);

        var assistant = Assert.IsType<BridgeEvent.AssistantMessage>(consumer.DrainEvents()[^1]);
        Assert.False(assistant.ThinkingRedacted);
        Assert.Equal("real cot", assistant.ThinkingContent);
    }
}
