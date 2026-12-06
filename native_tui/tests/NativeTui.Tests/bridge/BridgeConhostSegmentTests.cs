namespace NativeTui.Tests.Bridge;

/// <summary>
/// TASK182 — 禁用逐字流式（conhost 路径）时的正文分段与顺序门禁。
///
/// 真机缺陷（与 claude 同屏对比发现）：流式预览被关掉后 `token_delta` 完全不落项，
/// 整回合只有收尾那一条聚合 AssistantMessage 落定，走 InsertAtTurnStart 到轮首 ——
/// 于是「先说一句 → 读文件 → 再说一句 → 改文件 → 收尾」被折叠成「全部说完 → 再干所有活」，
/// 与 claude 在同一终端里的穿插顺序不同。修法：增量先缓冲，在工具边界落项。
/// </summary>
public sealed class BridgeConhostSegmentTests
{
    private static (ReplBridgeDriver Driver, ReplView View) Create(bool allowStreamingText)
    {
        var view = new ReplView();
        var spinner = new SpinnerItem();
        var banner = new BannerItem("0.0.0", "占位模型", "API 按量计费", "C:/placeholder");
        var driver = new ReplBridgeDriver(view, spinner, banner, allowStreamingText: allowStreamingText);
        view.Messages.Add(banner);
        view.Messages.Add(spinner);
        return (driver, view);
    }

    private static string[] Kinds(ReplView view) =>
        view.Messages.Items.Select(item => item.GetType().Name).ToArray();

    /// <summary>两条正文的落位与"这两条之间确实夹着工具项"—— 只锁顺序关系，不锁工具项的具体类型
    /// （连续 Read/Grep/Glob 会被 S6 聚合成 CollapsedToolGroupItem，换聚合规则不该让这条门禁红）。</summary>
    private static void AssertInterleaved(ReplView view)
    {
        var items = view.Messages.Items.ToArray();
        var first = Array.FindIndex(items, i => i is AssistantMessageItem { Text: "我先读一下" });
        var second = Array.FindIndex(items, i => i is AssistantMessageItem { Text: "已改好了" });
        Assert.True(first >= 0 && second >= 0, $"两段正文都要在：{string.Join("/", Kinds(view))}");
        Assert.True(first < second, "正文顺序必须与事件顺序一致");

        var between = items[(first + 1)..second];
        Assert.Contains(between, i => i is ToolCallItem or ToolResultItem or CollapsedToolGroupItem);

        // 聚合消息不再落第三条
        Assert.Equal(2, items.OfType<AssistantMessageItem>().Count());
    }

    [Fact]
    public void WithoutStreaming_MultiSegmentBody_StaysInterleavedWithTools()
    {
        var (driver, view) = Create(allowStreamingText: false);

        driver.AddMessage(new UserMessageItem("please read then edit notes"));
        driver.Apply(new BridgeEvent.TokenDelta(5, "我先读一下"));
        driver.Apply(new BridgeEvent.ToolCall("Read", "{\"file_path\":\"notes.txt\"}"));
        driver.Apply(new BridgeEvent.ToolResult("Read 3 lines", null, null, 0, false));
        driver.Apply(new BridgeEvent.TokenDelta(4, "已改好了"));
        // 收尾聚合 = 两段拼接（引擎行为）—— 必须被丢弃，不能再落一项
        driver.Apply(new BridgeEvent.AssistantMessage("我先读一下已改好了"));

        AssertInterleaved(view);
    }

    [Fact]
    public void WithoutStreaming_SingleSegmentTurn_KeepsAggregateMarkdown()
    {
        var (driver, view) = Create(allowStreamingText: false);

        driver.AddMessage(new UserMessageItem("打个招呼"));
        driver.Apply(new BridgeEvent.TokenDelta(3, "你好"));
        driver.Apply(new BridgeEvent.AssistantMessage("你好",
            new MarkdownDocument([new MarkdownParagraph([new MarkdownSegment("你好", MarkdownStyle.None)])])));

        // 无工具边界 = 单段回合：缓冲内容与聚合等价，走聚合的富文本路径（只一条）
        Assert.Equal(
            ["BannerItem", "UserMessageItem", "MarkdownMessageItem", "SpinnerItem"],
            Kinds(view));
    }

    [Fact]
    public void WithoutStreaming_Interrupted_KeepsBufferedText()
    {
        var (driver, view) = Create(allowStreamingText: false);

        driver.AddMessage(new UserMessageItem("开始"));
        driver.Apply(new BridgeEvent.TokenDelta(3, "说了一半"));
        driver.Apply(new BridgeEvent.TurnInterrupted());

        // 已收到的正文不丢：EndTurn 兜底把缓冲落成 partial
        var body = Assert.Single(view.Messages.Items.OfType<AssistantMessageItem>());
        Assert.Equal("说了一半", body.Text);
    }

    [Fact]
    public void WithStreaming_SegmentsUnchanged_NoBuffering()
    {
        var (driver, view) = Create(allowStreamingText: true);

        driver.AddMessage(new UserMessageItem("please read then edit notes"));
        driver.Apply(new BridgeEvent.TokenDelta(5, "我先读一下"));
        driver.Apply(new BridgeEvent.ToolCall("Read", "{\"file_path\":\"notes.txt\"}"));
        driver.Apply(new BridgeEvent.ToolResult("Read 3 lines", null, null, 0, false));
        driver.Apply(new BridgeEvent.TokenDelta(4, "已改好了"));
        driver.Apply(new BridgeEvent.AssistantMessage("我先读一下已改好了"));

        // 流式路径行为不变：同样是两段穿插、聚合丢弃
        AssertInterleaved(view);
    }
}
