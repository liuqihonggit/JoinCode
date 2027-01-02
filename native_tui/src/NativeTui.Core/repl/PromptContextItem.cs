namespace NativeTui.Core.Repl;

/// <summary>
/// 注入提示词折叠项（TASK145 — 每轮一条：本轮真实注入的系统提示词在 TUI 可见可回看）：
/// 塌缩单行摘要（左 rail ▎ + 第 N 轮注入 · 提示词 N 字符 · 工具 N 个 · 约 N tokens · 点击展开）。
/// 应用内命中模式 — 鼠标左键点击经 ReplShell.TryDispatchHitTestClick 分派 →
/// 打开该轮注入详情（transcript 备用屏）；hover 高亮经 Move 事件 + IsHovered（需鼠标追踪）。
/// 无鼠标追踪时降级 dim 纯文本（/prompt 键盘入口仍可用）。
/// 摘要行统计由 TokenUsage 回填本轮真实 prompt tokens。
/// </summary>
public sealed class PromptContextItem(int round, int promptChars, string content, string? toolInventory = null, int toolCount = 0) : IScrollItem
{
    /// <summary>命中标识前缀（后接轮次 — 多条注入项按 hit id 区分点击目标）。</summary>
    public const string HitIdPrefix = "prompt-context:";

    /// <summary>轮次序号（会话级 — 1 起，按注入先后递增）。</summary>
    public int Round { get; } = round;

    /// <summary>本轮注入的系统提示词字符数。</summary>
    public int PromptChars { get; } = promptChars;

    /// <summary>本轮注入的系统提示词全文（预处理后从上下文管理器读取）。</summary>
    public string Content { get; } = content;

    /// <summary>真实 prompt tokens（本轮 TokenUsage 回填 — null = 本轮未完成）。</summary>
    public int? PromptTokens { get; set; }

    /// <summary>本轮请求 tools 字段的工具数量（0 = 未上报/无工具）。</summary>
    public int ToolCount { get; } = toolCount;

    /// <summary>本轮请求 tools 字段的工具清单文本（每行 "名称: 摘要"；null = 无工具）。</summary>
    public string? ToolInventory { get; } = toolInventory;

    /// <summary>塌缩摘要行纯文本（TranscriptLines 投影共用 — 不含 emoji/rail 前缀，保留「第 N 轮注入」子串）。</summary>
    public string Summary => ToolCount > 0
        ? $"第 {Round} 轮注入 · 提示词 {PromptChars} 字符 · 工具 {ToolCount} 个"
        : $"第 {Round} 轮注入 · 提示词 {PromptChars} 字符";

    /// <summary>展开态（transcript 模态内查看全文 — /prompt 或点击置位）。</summary>
    public bool Expanded { get; set; }

    /// <summary>鼠标悬停态（应用内命中模式 — Move 事件经 HitTest 查询置位，渲染时切换样式）。</summary>
    public bool IsHovered { get; set; }

    /// <summary>展开内容（本轮系统提示词全文 + 请求 tools 字段工具清单）。</summary>
    public string ExpandedContent => ToolInventory is { Length: > 0 } tools
        ? Content + "\n\n【工具清单（本轮请求 tools）】\n" + tools
        : Content;

    /// <summary>命中标识 — 每轮唯一，参与鼠标单击命中（左键打开该轮注入详情）。</summary>
    public string HitTestId => $"{HitIdPrefix}{Round}";

    /// <summary>命中标识是否为注入项（前缀匹配 — 点击分派与 hover 共用）。</summary>
    public static bool IsPromptHit(string? hitId)
        => hitId is not null && hitId.StartsWith(HitIdPrefix, StringComparison.Ordinal);

    /// <summary>塌缩单行摘要（1 行）。</summary>
    public int MeasureHeight(int width) => 1;

    /// <summary>渲染摘要行（TASK426 — 分层 Rich spans：左 rail 语义色 / 轮次标签加粗 / 计数 chip 次级 /
    /// tokens 与展开提示 hint 弱化；按可用宽度从尾部降级丢弃 chip，窄屏不溢右缘、不裁半截字形）。
    /// 鼠标追踪启用 → 应用内命中模式：hover 时整行下划线高亮，非 hover 时 dim；
    /// 鼠标追踪禁用 → dim 纯文本（仅 /prompt 或 ctrl+o 键盘入口）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var avail = frame.Right - frame.X;
        if (avail <= 0)
        {
            return;
        }

        var hover = TuiDisplayFlags.MouseTrackingEnabled && IsHovered;
        var baseStyle = hover
            ? new TextStyle { Underline = true }
            : new TextStyle { Dim = true };

        var railStyle = baseStyle with { Foreground = theme.PromptBorder };
        // 轮次标签是这一行唯一主动层级：非 hover 时不再继承基线 Dim（Hierarchy=0 时仍回退旧 dim 基线）。
        var labelStyle = TuiTypography.HierarchyEnabled
            ? TuiTypography.Strong((hover ? baseStyle : new TextStyle()) with { Foreground = theme.Text })
            : baseStyle;
        var chipStyle = TuiTypography.Secondary(baseStyle);
        var hintStyle = TuiTypography.Hint(baseStyle);

        var railText = $"{Figures.BlockquoteBar} ";
        var segments = new List<(string Text, TextStyle Style)> { (railText, railStyle) };
        var used = RuneWidth.OfText(railText);

        var chips = new List<(string Text, TextStyle Style)>
        {
            ($"第 {Round} 轮注入", labelStyle),
            ($"提示词 {PromptChars} 字符", chipStyle),
        };
        if (ToolCount > 0)
        {
            chips.Add(($"工具 {ToolCount} 个", chipStyle));
        }

        if (PromptTokens is { } tokens)
        {
            chips.Add(($"约 {tokens} tokens", hintStyle));
        }

        if (TuiDisplayFlags.ClickExpandEnabled)
        {
            chips.Add(("点击展开", hintStyle));
        }

        foreach (var chip in chips)
        {
            var separator = segments.Count > 1 ? Figures.MiddotSeparator : string.Empty;
            var segmentText = separator + chip.Text;
            if (used + RuneWidth.OfText(segmentText) > avail)
            {
                break;
            }

            segments.Add((segmentText, chip.Style));
            used += RuneWidth.OfText(segmentText);
        }

        var col = frame.X;
        foreach (var segment in segments)
        {
            var styleId = screen.Styles.GetOrAdd(segment.Style);
            col = screen.WriteText(frame.Y, col, segment.Text, styleId, frame.Right);
        }
    }
}