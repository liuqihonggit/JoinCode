namespace NativeTui.Tests.Bridge;

/// <summary>
/// 回合内消息顺序门禁（TASK177）— 真机缺陷：conhost 关闭流式预览后，整轮正文只在回合结束
/// 一次性到达（一次 AssistantMessage 聚合多趟工具往返文本），落到 AddMessage 就排在轮末 ——
/// 于是「我先读一下再回答」+最终答复显示在它自己触发的工具结果**之后**，主屏与详情页同时倒序。
/// 这里锁住 fallback 插入点：正文必须落在本轮用户消息之后、本轮第一条工具项之前。
/// </summary>
public sealed class BridgeTurnOrderTests
{
    private static (ReplBridgeDriver Driver, ReplView View, SpinnerItem Spinner) Create(bool allowStreamingText)
    {
        var view = new ReplView();
        var spinner = new SpinnerItem();
        var banner = new BannerItem("0.0.0", "占位模型", "API 按量计费", "C:/placeholder");
        var driver = new ReplBridgeDriver(view, spinner, banner, allowStreamingText: allowStreamingText);
        view.Messages.Add(banner);
        view.Messages.Add(spinner);
        return (driver, view, spinner);
    }

    [Fact]
    public void AssistantText_WithoutStreaming_LandsBeforeThisTurnsToolItems()
    {
        var (driver, view, _) = Create(allowStreamingText: false);

        driver.AddMessage(new UserMessageItem("please read notes"));
        driver.AddMessage(new ToolCallItem("read", "{\"file_path\":\"notes.txt\"}"));
        driver.Apply(new BridgeEvent.ToolResult("ok", null, null, 0, false));
        driver.Apply(new BridgeEvent.AssistantMessage("我先读一下再回答"));

        var kinds = view.Messages.Items.Select(item => item.GetType().Name).ToArray();
        Assert.Equal(
            ["BannerItem", "UserMessageItem", "AssistantMessageItem", "ToolCallItem", "ToolResultItem", "SpinnerItem"],
            kinds);
    }

    [Fact]
    public void AssistantText_WithoutStreaming_KeepsTurnBoundaryAcrossMessages()
    {
        var (driver, view, _) = Create(allowStreamingText: false);

        // 第一轮：用户消息 → 工具 → 正文
        driver.AddMessage(new UserMessageItem("第一问"));
        driver.AddMessage(new ToolCallItem("read", "{}"));
        driver.Apply(new BridgeEvent.AssistantMessage("第一答"));

        // 第二轮：再来一条用户消息，正文不得回到上一轮之前
        driver.AddMessage(new UserMessageItem("第二问"));
        driver.Apply(new BridgeEvent.AssistantMessage("第二答"));

        var kinds = view.Messages.Items.Select(item => item.GetType().Name).ToArray();
        Assert.Equal(
            ["BannerItem", "UserMessageItem", "AssistantMessageItem", "ToolCallItem", "UserMessageItem", "AssistantMessageItem", "SpinnerItem"],
            kinds);
    }

    [Fact]
    public void AssistantText_WithoutUserMessage_FallsBackToAppend()
    {
        var (driver, view, _) = Create(allowStreamingText: false);

        // 无用户消息（启动提示 / 系统通知场景）→ 退回追加语义，不得抛
        driver.Apply(new BridgeEvent.AssistantMessage("系统自述"));

        Assert.IsType<AssistantMessageItem>(view.Messages.Items[^2]);
    }

    /// <summary>
    /// TASK181 — 流式路径不得把同一段正文渲染两遍：引擎在回合收尾发一条**全文** AssistantMessage，
    /// 而 tool_call 边界已把每段增量定格成项；聚合消息再落一项就是"顶部一份 + 下面按段又各一份"
    /// （TASK180 实机对比的 D2）。这里锁住：段在场时聚合消息被消费、正文保持工具间穿插的原顺序。
    /// </summary>
    [Fact]
    public void AssistantText_WithStreamedSegments_DoesNotDuplicateBody()
    {
        var (driver, view, _) = Create(allowStreamingText: true);

        driver.AddMessage(new UserMessageItem("please read then edit notes"));
        driver.Apply(new BridgeEvent.TokenDelta(3, "我先读一下。\n"));
        driver.Apply(new BridgeEvent.ToolCall("read", "{\"file_path\":\"notes.txt\"}"));
        driver.Apply(new BridgeEvent.ToolResult("1\tTODO", null, null, 0, false));
        driver.Apply(new BridgeEvent.TokenDelta(4, "读到了结构。\n"));
        driver.Apply(new BridgeEvent.AssistantMessage("我先读一下。\n读到了结构。\n"));

        var texts = view.Messages.Items.OfType<AssistantMessageItem>().Select(item => item.Text).ToArray();
        var kinds = view.Messages.Items.Select(item => item.GetType().Name).ToArray();

        // 聚合消息（全文）不得额外成项 — 否则 texts 里会出现"全文"那一份
        Assert.Equal(["我先读一下。\n", "读到了结构。\n"], texts);
        // 既有行为对齐（与 TASK422 留白无关）：Apply(ToolCall "read") 走工具聚合路由 → 收拢为
        // CollapsedToolGroupItem；两段正文仍按原顺序落在工具组前后。
        Assert.Equal(
            ["BannerItem", "UserMessageItem", "AssistantMessageItem", "CollapsedToolGroupItem", "AssistantMessageItem", "SpinnerItem"],
            kinds);
    }

    /// <summary>TASK181 — 分段 + 尾段落仍留在流式项里时，聚合消息到达要先把尾段落定格：
    /// 丢弃聚合不能连带丢掉最后一段（否则正文缺后半截）。</summary>
    [Fact]
    public void AssistantText_AggregateFold_KeepsTrailingSegment()
    {
        var (driver, view, _) = Create(allowStreamingText: true);

        driver.Apply(new BridgeEvent.TokenDelta(3, "第一段\n"));
        driver.Apply(new BridgeEvent.ToolCall("read", "{}"));
        driver.Apply(new BridgeEvent.ToolResult("ok", null, null, 0, false));
        driver.Apply(new BridgeEvent.TokenDelta(3, "第二段\n"));
        driver.Apply(new BridgeEvent.AssistantMessage("第一段\n第二段\n"));

        var texts = view.Messages.Items.OfType<AssistantMessageItem>().Select(item => item.Text).ToArray();

        Assert.Equal(["第一段\n", "第二段\n"], texts);
    }

    /// <summary>TASK181 — 段被裁掉（滚动区上限裁剪/会话清空）时不能连聚合一起丢：
    /// 首段不在列表里就退回"聚合落轮首"，宁可位置不完美也不能让整回合正文消失。</summary>
    [Fact]
    public void AssistantText_SegmentsPruned_FallsBackToAggregate()
    {
        var (driver, view, _) = Create(allowStreamingText: true);

        driver.Apply(new BridgeEvent.TokenDelta(3, "第一段\n"));
        driver.Apply(new BridgeEvent.ToolCall("read", "{}"));
        driver.Apply(new BridgeEvent.ToolResult("ok", null, null, 0, false));

        // 模拟裁剪：把已定格的段落项从滚动区摘掉
        var segmentIndex = view.Messages.IndexOf(view.Messages.Items.OfType<AssistantMessageItem>().First());
        view.Messages.RemoveAt(segmentIndex);

        driver.Apply(new BridgeEvent.AssistantMessage("第一段\n第二段\n"));

        Assert.Contains(view.Messages.Items, item => item is AssistantMessageItem { Text: "第一段\n第二段\n" });
    }

    /// <summary>TASK181 — 流式关闭（conhost）路径没有分段，聚合消息仍是唯一正文来源：
    /// 折叠判定必须放行，TASK177 的"落到轮首"语义保持不变。</summary>
    [Fact]
    public void AssistantText_NoSegments_AggregateStillLands()
    {
        var (driver, view, _) = Create(allowStreamingText: false);

        driver.AddMessage(new UserMessageItem("问一句"));
        driver.Apply(new BridgeEvent.ToolCall("read", "{}"));
        driver.Apply(new BridgeEvent.ToolResult("ok", null, null, 0, false));
        driver.Apply(new BridgeEvent.AssistantMessage("整轮正文"));

        var kinds = view.Messages.Items.Select(item => item.GetType().Name).ToArray();
        // 既有行为对齐（与 TASK422 留白无关）：Apply(ToolCall "read") 走工具聚合路由 → 连续 Read/Grep/Glob
        // 收拢为 CollapsedToolGroupItem（无独立 ToolCallItem/ToolResultItem）；正文仍落在其之前。
        Assert.Equal(
            ["BannerItem", "UserMessageItem", "AssistantMessageItem", "CollapsedToolGroupItem", "SpinnerItem"],
            kinds);
    }
}
