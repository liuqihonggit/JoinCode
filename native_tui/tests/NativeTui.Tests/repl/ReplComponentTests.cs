namespace NativeTui.Tests.Repl;

/// <summary>
/// 消息渲染 golden 测试 — 像素级对齐基准消息组件：
/// UserPromptMessage（整行灰底 + ❯ subtle 色 + 正文 text 色 + paddingRight=1，无 paddingLeft）、
/// AssistantTextMessage（● text 色 + minWidth 2 + 正文）、
/// AssistantToolUseMessage（● + bold 工具名 + 默认样式 (参数摘要)）、
/// MessageResponse（"  ⎿  " 前缀整体 dim + 默认正文）。
/// </summary>
public sealed class MessageRendererTests
{
    [Fact]
    public void UserMessage_FullRowGraySubtlePointerTextBody()
    {
        using var screen = new Screen(cols: 20, rows: 1);
        MessageRenderer.RenderUser(screen, new Rect(0, 0, 20, 1), Theme.Dark, "hi");
        var bg = screen.Styles.GetOrAdd(new TextStyle { Background = Theme.Dark.UserMessageBackground });
        // TASK426 排版层级：❯ 指针 Suggestion 强调色 + Strong 加粗（默认开关开启）；正文仍 text 色正常 weight。
        var pointer = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Suggestion, Bold = true, Background = Theme.Dark.UserMessageBackground });
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text, Background = Theme.Dark.UserMessageBackground });
        // ❯ 从 col 0 开始（基准 Box 无 paddingLeft），subtle 色 + 后跟 1 空格同 span
        Assert.Equal(new Rune(Figures.Pointer[0]), screen[0, 0].Value);
        Assert.Equal(pointer, screen[0, 0].StyleId);
        Assert.Equal(new Rune(' '), screen[0, 1].Value);
        Assert.Equal(pointer, screen[0, 1].StyleId);
        // 正文 text 色
        Assert.Equal(new Rune('h'), screen[0, 2].Value);
        Assert.Equal(body, screen[0, 2].StyleId);
        // 右 padding 1 空格 + 灰底填充整行（Box stretch 满行宽）
        Assert.Equal(bg, screen[0, 4].StyleId);
        Assert.Equal(bg, screen[0, 6].StyleId);
        Assert.Equal(bg, screen[0, 19].StyleId);
        Assert.Equal($"{Figures.Pointer} hi ", RowText.Of(screen, 0, 0, 5));
    }

    /// <summary>TASK069 ultrathink 彩虹文字 — 对齐基准 HighlightedThinkingText：用户消息正文命中
    /// `/\bultrathink\b/gi` 后逐字符 7 色循环（rainbow_red→violet），其余字符 text 色。</summary>
    [Fact]
    public void UserMessage_UltrathinkTrigger_RainbowPerChar()
    {
        using var screen = new Screen(cols: 40, rows: 1);
        MessageRenderer.RenderUser(screen, new Rect(0, 0, 40, 1), Theme.Dark, "use ultrathink now");
        var bg = Theme.Dark.UserMessageBackground;
        var rainbow = new[]
        {
            Theme.Dark.RainbowRed, Theme.Dark.RainbowOrange, Theme.Dark.RainbowYellow,
            Theme.Dark.RainbowGreen, Theme.Dark.RainbowBlue, Theme.Dark.RainbowIndigo,
            Theme.Dark.RainbowViolet,
        };
        // 正文从 col 2 起："use " 占 col 2-5，"ultrathink" 从 col 6 起逐字符上色
        var bodyStart = 6;
        for (var i = 0; i < 10; i++)
        {
            var expected = screen.Styles.GetOrAdd(new TextStyle { Foreground = rainbow[i % 7], Background = bg });
            Assert.Equal(expected, screen[0, bodyStart + i].StyleId);
        }
        // "use " 前缀与 " now" 后缀仍是 text 色
        var text = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text, Background = bg });
        Assert.Equal(text, screen[0, 2].StyleId);
        Assert.Equal(text, screen[0, 17].StyleId); // " now" 的 n
    }

    [Fact]
    public void AssistantMessage_BulletAndBodyInTextColor()
    {
        using var screen = new Screen(cols: 20, rows: 1);
        MessageRenderer.RenderAssistant(screen, new Rect(0, 0, 20, 1), Theme.Dark, "hello");
        // TASK426 排版层级：● 圆点 Claude 品牌色 + Strong 加粗；正文仍 text 色正常 weight。
        var bullet = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Claude, Bold = true });
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text });
        Assert.Equal(new Rune(Figures.MessageBullet[0]), screen[0, 0].Value);
        Assert.Equal(bullet, screen[0, 0].StyleId);
        Assert.Equal(new Rune(' '), screen[0, 1].Value);
        Assert.Equal(new Rune('h'), screen[0, 2].Value);
        Assert.Equal(body, screen[0, 2].StyleId);
        Assert.Equal($"{Figures.MessageBullet} hello", RowText.Of(screen, 0, 0, 7));
    }

    [Fact]
    public void ToolCall_BoldToolNameAndDefaultArgs()
    {
        using var screen = new Screen(cols: 40, rows: 1);
        var bold = screen.Styles.GetOrAdd(new TextStyle { Bold = true });
        // TASK426 排版层级：工具名 Strong 加粗；括号/参数 Secondary dim。
        var args = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        MessageRenderer.RenderToolCall(screen, new Rect(0, 0, 40, 1), Theme.Dark, "Read", "src/main.rs");
        Assert.Equal(new Rune(Figures.MessageBullet[0]), screen[0, 0].Value);
        Assert.Equal(bold, screen[0, 2].StyleId);
        Assert.Equal("Read", RowText.Of(screen, 0, 2, 4));
        // 参数摘要紧跟 bold 段之后（无间隔），Secondary dim 样式
        Assert.Equal(args, screen[0, 6].StyleId);
        Assert.Equal(new Rune('('), screen[0, 6].Value);
    }

    [Fact]
    public void ToolResult_DimIndentPrefix()
    {
        using var screen = new Screen(cols: 40, rows: 1);
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        MessageRenderer.RenderToolResult(screen, new Rect(0, 0, 40, 1), Theme.Dark, "42 lines");
        // "  ⎿  " 前缀整体 dim（基准 MessageResponse: dimColor 的单一 Text span），正文默认
        Assert.Equal(new Rune(' '), screen[0, 0].Value);
        Assert.Equal(new Rune('⎿'), screen[0, 2].Value);
        Assert.Equal(dim, screen[0, 2].StyleId);
        Assert.Equal(dim, screen[0, 4].StyleId);
        Assert.Equal(0, screen[0, 5].StyleId);
        Assert.Equal(new Rune('4'), screen[0, 5].Value);
    }

    [Fact]
    public void UserMessage_TruncatesToFrame()
    {
        using var screen = new Screen(cols: 5, rows: 1);
        MessageRenderer.RenderUser(screen, new Rect(0, 0, 5, 1), Theme.Dark, "long text here");
        // 灰底仍是整行 5 格（paddingRight=1，正文区 width-3）
        var bg = screen.Styles.GetOrAdd(new TextStyle { Background = Theme.Dark.UserMessageBackground });
        Assert.Equal(bg, screen[0, 4].StyleId);
    }
}

/// <summary>
/// 输入框 golden 测试 — 像素级对齐基准 PromptInput.tsx 标志性样式：
/// 上下全宽纯 ─ 分隔线（borderStyle=round 但 borderLeft/Right=false → 无角字符）
/// + ❯ 提示符（busy 时 dim）+ 光标（文本 offset 处字符反色，行尾为反色空格块，屏幕列 = 前缀 2 + offset）。
/// </summary>
public sealed class PromptInputBoxTests
{
    [Fact]
    public void Render_TopAndBottomFullWidthRules()
    {
        using var screen = new Screen(cols: 14, rows: 3);
        var box = new PromptInputBox();
        box.Render(screen, new Rect(0, 0, 14, 3), Theme.Dark, text: "hi", cursorCol: 2);
        var border = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.PromptBorder });
        var pad = PromptInputBox.ContentPaddingX;
        // 顶/底分隔线始终占满整框宽度（TASK422 内部左右 padding 只内缩文本列，不切边框线）
        var rule = new string('─', 14);
        Assert.Equal(rule, RowText.Of(screen, 0, 0, 14));
        Assert.Equal(rule, RowText.Of(screen, 2, 0, 14));
        Assert.Equal(border, screen[0, 0].StyleId);
        Assert.Equal(border, screen[2, 13].StyleId);
        // 中间行 ❯ hi（❯ 默认色，非 busy 不 dim；TASK426 提示符 Strong 强调）
        var strong = screen.Styles.GetOrAdd(TuiTypography.Strong(TextStyle.Default));
        Assert.Equal(strong, screen[1, pad].StyleId);
        Assert.Equal($"{Figures.Pointer} hi", RowText.Of(screen, 1, pad, 4).TrimEnd());
    }

    [Fact]
    public void Render_CursorAtEndIsInverseSpace()
    {
        using var screen = new Screen(cols: 12, rows: 3);
        var box = new PromptInputBox();
        box.Render(screen, new Rect(0, 0, 12, 3), Theme.Dark, text: "hi", cursorCol: 2);
        var inverse = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
        // 光标在文本 offset 2（"hi" 之后）→ 屏幕列 = 左 padding + 前缀 2 + 2，反色空格块
        var col = PromptInputBox.ContentPaddingX + 4;
        Assert.Equal(new Rune(' '), screen[1, col].Value);
        Assert.Equal(inverse, screen[1, col].StyleId);
    }

    [Fact]
    public void Render_CursorMidTextInvertsCharUnderCursor()
    {
        using var screen = new Screen(cols: 12, rows: 3);
        var box = new PromptInputBox();
        box.Render(screen, new Rect(0, 0, 12, 3), Theme.Dark, text: "hi", cursorCol: 1);
        var inverse = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
        // 光标在 'h' 与 'i' 之间 → 'i'（屏幕列 padding + 3）反色
        var col = PromptInputBox.ContentPaddingX + 3;
        Assert.Equal(new Rune('i'), screen[1, col].Value);
        Assert.Equal(inverse, screen[1, col].StyleId);
    }

    [Fact]
    public void Render_DimPointerWhenBusy()
    {
        using var screen = new Screen(cols: 12, rows: 3);
        var box = new PromptInputBox();
        box.Render(screen, new Rect(0, 0, 12, 3), Theme.Dark, text: "", cursorCol: 0, busy: true);
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var col = PromptInputBox.ContentPaddingX;
        Assert.Equal(new Rune(Figures.Pointer[0]), screen[1, col].Value);
        Assert.Equal(dim, screen[1, col].StyleId);
    }

    [Fact]
    public void Render_GhostSuffixDimmedAfterText()
    {
        using var screen = new Screen(cols: 20, rows: 3);
        var box = new PromptInputBox();
        box.Render(screen, new Rect(0, 0, 20, 3), Theme.Dark, text: "run /comp", cursorCol: 9, ghostSuffix: "act");
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var inverse = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
        // ghost "act" 自文本末尾列（padding + 前缀 2 + 9 文本）起；光标也在该列 → 首字符 'a' 反色（基准光标覆盖 ghost 起点）
        var ghostCol = PromptInputBox.ContentPaddingX + 11;
        Assert.Equal("act", RowText.Of(screen, 1, ghostCol, 3));
        Assert.Equal(inverse, screen[1, ghostCol].StyleId);
        // 后续 ghost 字符 dim 渲染
        Assert.Equal(dim, screen[1, ghostCol + 1].StyleId);
        Assert.Equal(dim, screen[1, ghostCol + 2].StyleId);
        // 正文保持默认样式
        Assert.Equal(0, screen[1, PromptInputBox.ContentPaddingX + 2].StyleId);
    }

    [Fact]
    public void Render_GhostSuffixTruncatedToFrame()
    {
        using var screen = new Screen(cols: 8, rows: 3);
        var box = new PromptInputBox();
        // 文本 "hi" 之后 ghost "xyz" 起于 padding + 4，frame 右侧 padding 列留空 → 只放下 "xy"
        box.Render(screen, new Rect(0, 0, 8, 3), Theme.Dark, text: "hi", cursorCol: 2, ghostSuffix: "xyzw");
        var pad = PromptInputBox.ContentPaddingX;
        Assert.Equal("xy", RowText.Of(screen, 1, pad + 4, 8 - pad - (pad + 4)));
    }

    [Fact]
    public void Render_EmptyGhostSuffix_NoExtraCells()
    {
        using var screen = new Screen(cols: 12, rows: 3);
        var box = new PromptInputBox();
        box.Render(screen, new Rect(0, 0, 12, 3), Theme.Dark, text: "hi", cursorCol: 2, ghostSuffix: "");
        // 空 ghost：光标列（padding + 4）之外无渲染（下一列空白）
        Assert.Equal(Cell.Blank, screen[1, PromptInputBox.ContentPaddingX + 5]);
    }
}

/// <summary>
/// 底部状态栏 golden 测试 — 像素级对齐基准 PromptInputFooter（文案汉化 + jcc 引擎模式集合）：
/// 行1 左侧（激活模式 `{symbol} {中文标题} 已开启` 模式色 + dim `（shift+tab 切换）`
/// + busy dim ` · esc 打断` / 非 busy agents 导航提示 dim ` · {AgentsHint}`）；
/// 标准模式（auto，引擎默认）dim `? 查看快捷键`（busy 时 `esc 打断`）；
/// 行1 右侧 Notifications 登录错误（error 色右对齐）；
/// 行2 右侧通知（dim 右对齐，Notification 非空时占行）。
/// </summary>
public sealed class FooterBarTests
{
    [Fact]
    public void PlanMode_SymbolTitleOnWithCycleHint()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Plan });
        var modeStyle = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = Theme.Dark.PlanMode }));
        var text = RowText.Of(screen, 0, 0, 60).TrimEnd();
        Assert.StartsWith("⏸ 计划模式 已开启", text);
        Assert.Contains("（shift+tab 切换）", text);
        Assert.Equal(modeStyle, screen[0, 0].StyleId);
    }

    [Fact]
    public void BypassMode_ErrorColorSymbolTitle()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Bypass });
        var error = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = Theme.Dark.Error }));
        var text = RowText.Of(screen, 0, 0, 60).TrimEnd();
        Assert.StartsWith("⏵⏵ 全放行 已开启", text);
        Assert.Equal(error, screen[0, 0].StyleId);
    }

    [Fact]
    public void AutoMode_ShortcutsHintDim()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState());
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        Assert.Equal("? 查看快捷键", RowText.Of(screen, 0, 0, 60).TrimEnd());
        Assert.Equal(dim, screen[0, 0].StyleId);
    }

    [Fact]
    public void AutoModeBusy_InterruptHintDim()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Busy = true });
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        Assert.Equal("esc 打断", RowText.Of(screen, 0, 0, 60).TrimEnd());
        Assert.Equal(dim, screen[0, 0].StyleId);
    }

    [Fact]
    public void BusyMode_AppendsInterruptHintWithMiddot()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Ask, Busy = true });
        var text = RowText.Of(screen, 0, 0, 60).TrimEnd();
        Assert.StartsWith("⏵⏵ 询问模式 已开启", text);
        Assert.Contains(" · esc 打断", text);
    }

    [Fact]
    public void UnattendedMode_WarningColorAndAgentsHintSuffix()
    {
        using var screen = new Screen(cols: 80, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 80, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Unattended, AgentsHint = "← agents" });
        var warning = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = Theme.Dark.Warning }));
        var text = RowText.Of(screen, 0, 0, 80).TrimEnd();
        Assert.Equal("⏵⏵ 无人值守 已开启（shift+tab 切换） · ← agents", text);
        Assert.Equal(warning, screen[0, 0].StyleId);
    }

    [Fact]
    public void LoginError_RightAlignedInErrorColor()
    {
        // TASK069 N3 — 宽屏（≥80）LoginError 行 1 右对齐语义守卫（窄屏独立行见 FooterBarNarrowScreenTests）
        using var screen = new Screen(cols: 100, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 100, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Auto, LoginError = "未登录 · 运行 /login" });
        var error = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Error });
        // 右对齐：文本 20 屏幕列（中文每字 2 列）→ 起始 col 80（Right=100）
        Assert.Equal("未登录 · 运行 /login", RowText.Of(screen, 0, 80, 20));
        Assert.Equal(error, screen[0, 80].StyleId);
        Assert.Equal(error, screen[0, 99].StyleId);
    }

    [Fact]
    public void Notification_OverlaySlotRightAlignedDim()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        var state = new FooterState { Mode = PermissionMode.Auto, Notification = "◐ medium · /effort" };
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, state);
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        // 浮层槽（模式行）右对齐：文本 18 列 → 起始 col 42（Right=60）
        Assert.Equal("◐ medium · /effort", RowText.Of(screen, 0, 42, 18));
        Assert.Equal(dim, screen[0, 42].StyleId);
    }

    [Fact]
    public void MeasureHeight_SingleRowWithNotification()
    {
        var footer = new FooterBar();
        Assert.Equal(1, footer.MeasureHeight(new FooterState { Mode = PermissionMode.Auto }));
        // TASK428 P0-1：静态通知浮层槽不占常驻行
        Assert.Equal(1, footer.MeasureHeight(new FooterState { Notification = "◐ medium · /effort" }));
    }

    /// <summary>M8-7 上下文余量告警 — 行2 右对齐三色形态（TokenWarning.tsx:166-177 汉化）：
    /// Warning 级 warning 色 / Critical 级 error 色；与 Notification 共存时告警优先（持续告警语义 > 临时通知）。</summary>
    [Fact]
    public void ContextWarning_WarningLevel_SecondRowRightAlignedWarningColor()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState
        {
            Mode = PermissionMode.Auto,
            ContextWarning = "上下文不足 (20%) · 运行 /compact",
            ContextWarningLevel = ContextAlertLevel.Warning,
        });
        var warning = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Warning });
        // 文本 32 屏幕列（中文 7 字 ×2 + "(20%) · " 9 + "/compact" 8 + 空格）→ 起始 col 28（Right=60）
        Assert.Equal("上下文不足 (20%) · 运行 /compact", RowText.Of(screen, 1, 28, 32));
        Assert.Equal(warning, screen[1, 28].StyleId);
        Assert.Equal(warning, screen[1, 59].StyleId);
    }

    [Fact]
    public void ContextWarning_CriticalLevel_SecondRowRightAlignedErrorColor()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState
        {
            Mode = PermissionMode.Auto,
            ContextWarning = "上下文告急 (8%) · 运行 /compact",
            ContextWarningLevel = ContextAlertLevel.Critical,
        });
        var error = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Error });
        // 文本 31 屏幕列（中文 7 字 ×2 + "(8%) · " 8 + "运行" 4 + "/compact" 8 + 空格 1）→ 起始 col 29
        Assert.Equal("上下文告急 (8%) · 运行 /compact", RowText.Of(screen, 1, 29, 31));
        Assert.Equal(error, screen[1, 29].StyleId);
        Assert.Equal(error, screen[1, 59].StyleId);
    }

    /// <summary>告警常驻行（行2），静态通知浮层槽（模式行）— 告警持续态占常驻行，通知浮层不增行；
    /// 通知文本不进入告警常驻行（TASK428 P0-1 浮层/常驻分层）。</summary>
    [Fact]
    public void ContextWarning_KeepsResidentRow_NotificationStaysOverlay()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, new FooterState
        {
            Mode = PermissionMode.Auto,
            Notification = "◐ 中等 · /effort",
            ContextWarning = "上下文告急 (8%) · 运行 /compact",
            ContextWarningLevel = ContextAlertLevel.Critical,
        });
        var error = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Error });
        Assert.Equal("上下文告急 (8%) · 运行 /compact", RowText.Of(screen, 1, 29, 31));
        // 通知文本不出现在告警常驻行（浮层槽在模式行）
        Assert.DoesNotContain("◐", RowText.Of(screen, 1, 0, 29));
        Assert.Equal(error, screen[1, 29].StyleId);
    }

    [Fact]
    public void MeasureHeight_TwoRowsWithContextWarning()
    {
        var footer = new FooterBar();
        Assert.Equal(2, footer.MeasureHeight(new FooterState { ContextWarning = "上下文不足 (20%) · 运行 /compact" }));
        Assert.Equal(1, footer.MeasureHeight(new FooterState { Mode = PermissionMode.Auto }));
    }
}

/// <summary>行文本提取辅助（golden 断言用）。</summary>
internal static class RowText
{
    /// <summary>拼接指定行 [col, col+width) 的字符值（跳过 SpacerTail 占位列 — 宽字符只输出 rune 一次，与 Screen 渲染语义一致）。</summary>
    public static string Of(Screen screen, int row, int col, int width)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < width; i++)
        {
            if (screen[row, col + i].Width == CellWidth.SpacerTail)
            {
                continue;
            }

            builder.Append(screen[row, col + i].Value.ToString());
        }

        return builder.ToString();
    }
}
