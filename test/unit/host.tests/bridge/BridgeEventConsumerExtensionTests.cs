namespace Host.Tests.Bridge;

/// <summary>
/// BridgeEventConsumer 新增投影测试 — 工具结果原始输出投影（raw_output/hidden_lines，
/// 对齐基准 terminal.ts renderTruncatedContent 的 PADDING 预截断语义：多行折叠、超长预截断防 64MB、
/// 单行零破坏旧 golden）+ OnDone 用量汇总发射（token_usage 紧随 assistant_message；usage null 不发）。
/// </summary>
public sealed class BridgeEventConsumerExtensionTests
{
    private static (BridgeEventConsumer Consumer, StringWriter Out) Create(Func<long>? wallClock = null)
    {
        var @out = new StringWriter();
        var consumer = new BridgeEventConsumer(@out, wallClock);
        return (consumer, @out);
    }

    /// <summary>多行结果（5 行）— rawOutput 全文携带 + hiddenLines = 5 − 3 = 2（折叠隐藏行数权威投影）。</summary>
    [Fact]
    public void OnToolEnd_MultiLineResult_CarriesRawOutputAndHiddenLines()
    {
        var (consumer, @out) = Create();

        consumer.OnToolEnd("Bash", "line1\nline2\nline3\nline4\nline5", ToolCallId.From("call-1"), isError: false, patch: null);

        Assert.Equal(
            "{\"type\":\"tool_result\",\"summary\":\"line1\\nline2\\nline3\\nline4\\nline5\",\"rawOutput\":\"line1\\nline2\\nline3\\nline4\\nline5\",\"hiddenLines\":2}\n",
            @out.ToString());
    }

    /// <summary>单行结果 — rawOutput 不投影（summary 已完整表达），旧 JSON golden 逐字节零破坏。</summary>
    [Fact]
    public void OnToolEnd_SingleLineResult_OmitsRawOutputLegacyGolden()
    {
        var (consumer, @out) = Create();

        consumer.OnToolEnd("Read", "41 lines", ToolCallId.From("call-1"), isError: false, patch: null);

        Assert.Equal("{\"type\":\"tool_result\",\"summary\":\"41 lines\"}\n", @out.ToString());
    }

    /// <summary>4 行结果 — 基准特例（折叠外仅多 1 行 → 全显）：rawOutput 全文 + hiddenLines 0 不输出。</summary>
    [Fact]
    public void OnToolEnd_FourLineResult_AllShownNoHidden()
    {
        var (consumer, @out) = Create();

        consumer.OnToolEnd("Bash", "a\nb\nc\nd", ToolCallId.From("call-1"), isError: false, patch: null);

        Assert.Equal(
            "{\"type\":\"tool_result\",\"summary\":\"a\\nb\\nc\\nd\",\"rawOutput\":\"a\\nb\\nc\\nd\"}\n",
            @out.ToString());
    }

    /// <summary>TASK146 — 常见 read 输出（40 行/约 2.4KB，超旧 960 字符渲染前缀预算）：rawOutput 必须保全文，
    /// 点击原地展开才能看到更多行（旧行为截到 960 → 展开零新增行 = 数据丢失）。</summary>
    [Fact]
    public void OnToolEnd_ReadOutputBeyondLegacyRenderBudget_KeepsFullRawOutput()
    {
        var (consumer, @out) = Create();
        var text = string.Join("\n", Enumerable.Range(0, 40).Select(static i => $"line {i} " + new string('x', 50)));

        consumer.OnToolEnd("Read", text, ToolCallId.From("call-1"), isError: false, patch: null);

        using var doc = JsonDocument.Parse(@out.ToString().TrimEnd('\n'));
        Assert.Equal(text, doc.RootElement.GetProperty("rawOutput").GetString());
        Assert.Equal(37, doc.RootElement.GetProperty("hiddenLines").GetInt32());
    }

    /// <summary>超长多行结果（约 122KB）— 预截断防 64MB 语义：rawOutput 截至 64K 上限 + 尾部截断注记，
    /// hiddenLines = 存量内容行数 − 3（展开可见行数口径，注记行说明数据缺失）。</summary>
    [Fact]
    public void OnToolEnd_HugeMultiLineResult_PreTruncatedToLimit()
    {
        var (consumer, @out) = Create();
        var hugeResult = string.Join("\n", Enumerable.Range(0, 2000).Select(static _ => new string('x', 60)));

        consumer.OnToolEnd("Bash", hugeResult, ToolCallId.From("call-1"), isError: false, patch: null);

        using var doc = JsonDocument.Parse(@out.ToString().TrimEnd('\n'));
        var raw = doc.RootElement.GetProperty("rawOutput").GetString();
        Assert.NotNull(raw);
        Assert.StartsWith(hugeResult[..(64 * 1024)], raw);
        Assert.EndsWith("已截断)", raw);
        // 折叠隐藏行数 = 存量内容行数 − 3 预览（展开可达的行数口径）
        var storedLines = 1 + raw.AsSpan().Count('\n');
        Assert.Equal(storedLines - 3, doc.RootElement.GetProperty("hiddenLines").GetInt32());
    }

    /// <summary>OnDone 带 usage — assistant_message 之后发 token_usage（回合收尾汇总行序）。</summary>
    [Fact]
    public void OnDone_WithUsage_EmitsTokenUsageAfterAssistantMessage()
    {
        var (consumer, @out) = Create();

        consumer.OnText("hi");
        consumer.OnDone(new TokenUsage(100, 50), "m");

        Assert.Equal(
            "{\"type\":\"token_delta\",\"length\":2,\"text\":\"hi\"}\n" +
            "{\"type\":\"assistant_message\",\"text\":\"hi\"}\n" +
            "{\"type\":\"token_usage\",\"inputTokens\":100,\"outputTokens\":50}\n",
            @out.ToString());
    }

    /// <summary>OnDone 无 usage — 不发 token_usage（无数据不噪音）。</summary>
    [Fact]
    public void OnDone_WithoutUsage_OmitsTokenUsage()
    {
        var (consumer, @out) = Create();

        consumer.OnText("hi");
        consumer.OnDone(null, null);

        Assert.Equal(
            "{\"type\":\"token_delta\",\"length\":2,\"text\":\"hi\"}\n" +
            "{\"type\":\"assistant_message\",\"text\":\"hi\"}\n",
            @out.ToString());
    }

    /// <summary>OnDone 无正文带 usage — 仍发 token_usage（纯工具回合的用量汇总不丢）。</summary>
    [Fact]
    public void OnDone_EmptyTextWithUsage_StillEmitsTokenUsage()
    {
        var (consumer, @out) = Create();

        consumer.OnDone(new TokenUsage(7, 3), null);

        Assert.Equal("{\"type\":\"token_usage\",\"inputTokens\":7,\"outputTokens\":3}\n", @out.ToString());
    }

    /// <summary>Reset 后新回合 — usage 逐回合发射无跨回合抑制（每回合 OnDone 独立汇总）。</summary>
    [Fact]
    public void OnDone_AcrossReset_EmitsTokenUsageEachTurn()
    {
        var (consumer, @out) = Create();

        consumer.OnDone(new TokenUsage(1, 1), null);
        consumer.Reset();
        consumer.OnText("t");
        consumer.OnDone(new TokenUsage(2, 2), null);

        Assert.Equal(2, @out.ToString().Split('\n').Count(static line => line.Contains("\"token_usage\"")));
    }

    /// <summary>工具进度映射（TASK065 P3）— OnToolProgress → tool_progress 事件行
    ///（progressType 透传引擎侧既有类型；多行 message 经 JSON 转义保真 — Bash 执行中输出快照）。</summary>
    [Fact]
    public void OnToolProgress_EmitsToolProgressEventLine()
    {
        var (consumer, @out) = Create();

        consumer.OnToolProgress("Bash", "bash_progress", "line1\nline2");

        Assert.Equal(
            "{\"type\":\"tool_progress\",\"toolName\":\"Bash\",\"progressType\":\"bash_progress\",\"message\":\"line1\\nline2\"}\n",
            @out.ToString());
    }

    /// <summary>工具进度 null message — 空串投影（TUI 侧更新为空尾巴自然收敛，事件形状恒定不带 null 字段）。</summary>
    [Fact]
    public void OnToolProgress_NullMessage_ProjectsEmptyString()
    {
        var (consumer, @out) = Create();

        consumer.OnToolProgress("Bash", "bash_progress", null);

        Assert.Equal(
            "{\"type\":\"tool_progress\",\"toolName\":\"Bash\",\"progressType\":\"bash_progress\",\"message\":\"\"}\n",
            @out.ToString());
    }

    /// <summary>工具执行序列行序（TASK065 P3）— OnToolStart → OnToolProgress → OnToolEnd
    /// 产出 tool_call → tool_progress → tool_result 行序（流式进度夹在调用与结果之间 — TUI 侧
    /// 流式项建项/替换时序的数据源契约）。</summary>
    [Fact]
    public void OnToolSequence_ProgressFlowsBetweenCallAndResult()
    {
        var (consumer, @out) = Create();

        consumer.OnToolStart("Bash", ToolCallId.From("call-1"), "{\"command\":\"ls\"}");
        consumer.OnToolProgress("Bash", "bash_progress", "file.txt");
        consumer.OnToolEnd("Bash", "1 file", ToolCallId.From("call-1"), isError: false, patch: null);

        Assert.Equal(
            "{\"type\":\"tool_call\",\"name\":\"Bash\",\"args\":\"{\\\"command\\\":\\\"ls\\\"}\"}\n" +
            "{\"type\":\"tool_progress\",\"toolName\":\"Bash\",\"progressType\":\"bash_progress\",\"message\":\"file.txt\"}\n" +
            "{\"type\":\"tool_result\",\"summary\":\"1 file\"}\n",
            @out.ToString());
    }
}
