// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace NativeTui.Tests.Bridge;

/// <summary>
/// 流式项跨工具边界测试（TASK069 B-4 — 对齐基准 messages.ts:3003 新 content_block_start
/// 清空流式文本）：agent loop 真实序列 text→tool→text 时，工具调用开启即定格前段正文
/// 为 partial（新文本进新流式项 — 不追加到工具之前的旧项），落定无重复无错序。
/// </summary>
public sealed class StreamingItemToolBoundaryTests
{
    private readonly ReplView _view = new();
    private readonly SpinnerItem _spinner = new();
    private readonly BannerItem _banner = new("0.0.0", "占位模型", "API 按量计费", @"C:\placeholder");
    private readonly ReplBridgeDriver _driver;

    public StreamingItemToolBoundaryTests()
    {
        _driver = new ReplBridgeDriver(_view, _spinner, _banner);
        _view.Messages.Add(_banner);
        _view.Messages.Add(_spinner);
    }

    /// <summary>工具调用开启 — 已流式正文定格为 partial（工具前文本不丢、不吞并后续）。</summary>
    [Fact]
    public void ToolCall_AfterPartialText_FinalizesStreamingAsPartial()
    {
        _driver.Apply(new BridgeEvent.TurnStarted());
        _driver.Apply(new BridgeEvent.TokenDelta(6, "第一段"));

        _driver.Apply(new BridgeEvent.ToolCall("Bash", "{}"));

        Assert.Contains(_view.Messages.Items, static item => item is AssistantMessageItem { Text: "第一段" });
        // 工具项在 partial 之后
        var partialIndex = IndexOf(static item => item is AssistantMessageItem { Text: "第一段" });
        var toolIndex = IndexOf(static item => item is ToolCallItem);
        Assert.True(partialIndex < toolIndex, "partial 应在工具项之前");
    }

    /// <summary>工具后新文本进新流式项（B-4 核心 — 不追加到工具前的旧流式项）。</summary>
    [Fact]
    public void TextAfterTool_AppendsToNewStreamingItem_AfterTool()
    {
        _driver.Apply(new BridgeEvent.TurnStarted());
        _driver.Apply(new BridgeEvent.TokenDelta(6, "第一段"));
        _driver.Apply(new BridgeEvent.ToolCall("Bash", "{}"));
        _driver.Apply(new BridgeEvent.ToolResult("完成", null, null, 0));

        _driver.Apply(new BridgeEvent.TokenDelta(6, "第二段"));

        // 落定前：流式项在工具结果之后
        var streamingIndex = IndexOf(static item => item is StreamingTextItem);
        var toolIndex = IndexOf(static item => item is ToolCallItem);
        Assert.True(toolIndex < streamingIndex, "新流式项应在工具项之后");

        // 落定：两段文本各归其位、无重复合并
        _driver.Apply(new BridgeEvent.AssistantMessage("第一段\n\n第二段"));
        Assert.Equal(0, CountOf(static item => item is StreamingTextItem));
        // TASK181 改判：聚合消息（整回合全文）与已上屏的各段同源，段在场时直接折叠掉 ——
        // 旧行为把它再落一项，正文在屏幕上出现两遍（TASK069 当时登记为"协议粒度限制"，
        // TASK180 实机对比确认它就是用户可见的重复，改在 Driver 侧复位）。
        Assert.Equal(2, CountOf(static item => item is AssistantMessageItem));
        Assert.Equal(1, CountOf(static item => item is AssistantMessageItem { Text: "第一段" }));
        Assert.Equal(1, CountOf(static item => item is AssistantMessageItem { Text: "第二段" }));
        Assert.Equal(0, CountOf(static item => item is AssistantMessageItem { Text: "第一段\n\n第二段" }));
        // 顺序：partial → 工具 → 尾段落
        Assert.True(IndexOf(static item => item is AssistantMessageItem { Text: "第一段" })
            < IndexOf(static item => item is ToolCallItem));
        Assert.True(IndexOf(static item => item is ToolCallItem)
            < IndexOf(static item => item is AssistantMessageItem { Text: "第二段" }));
    }

    /// <summary>回归：注入流式 Markdown 投影器时，流式落定必须产出 MarkdownMessageItem 而非退化为纯文本。</summary>
    [Fact]
    public void FinalizeStreaming_WithStreamingProjector_ProjectsMarkdownMessageItem()
    {
        var projector = new StubStreamingProjector();
        var driver = new ReplBridgeDriver(_view, _spinner, _banner, streamingProjector: projector);
        driver.Apply(new BridgeEvent.TurnStarted());
        driver.Apply(new BridgeEvent.TokenDelta(20, "## 标题\n\n- [文档](https://example.com)"));
        driver.Apply(new BridgeEvent.ToolCall("round_gate", "{}"));

        var mdItem = Assert.Single(_view.Messages.Items.OfType<MarkdownMessageItem>());
        Assert.NotEmpty(mdItem.Document.Blocks);
    }

    private sealed class StubStreamingProjector : IStreamingMarkdownProjector
    {
        public StreamingMarkdownProjection Project(string accumulated) =>
            new(
                [new MarkdownHeading(2, [new MarkdownSegment("标题", MarkdownStyle.None)])],
                string.Empty,
                null);
    }

    private int IndexOf(Func<IScrollItem, bool> predicate)
    {
        for (var i = 0; i < _view.Messages.Items.Count; i++)
        {
            if (predicate(_view.Messages.Items[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private int CountOf(Func<IScrollItem, bool> predicate)
    {
        var count = 0;
        for (var i = 0; i < _view.Messages.Items.Count; i++)
        {
            if (predicate(_view.Messages.Items[i]))
            {
                count++;
            }
        }

        return count;
    }
}
