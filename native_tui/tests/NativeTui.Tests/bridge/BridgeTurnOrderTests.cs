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
}
