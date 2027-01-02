namespace NativeTui.Core.Repl;

/// <summary>
/// 底部状态栏 — 像素级对齐基准 PromptInputFooter（row + space-between + paddingX=2），文案汉化：
/// 行 1 左侧：激活模式 `{symbol} {中文标题} 已开启`（模式色）+dim `（shift+tab 切换）`
/// + busy dim ` · esc 打断`（U+00B7）/ 非 busy 且有 agents 提示 dim ` · {AgentsHint}`；
/// 标准模式（引擎默认 auto）dim `? 查看快捷键`（busy 时 `esc 打断`）；
/// 行 1 右侧 Notifications 登录错误（error 色右对齐）；
/// 行 2 起右侧为**多行堆叠列**（TASK069 N2 — 对齐基准 Notifications.tsx:203 `flexDirection="column"`：
/// 各来源各自成行并行显示，不再单槽互斥），自上而下：自定义状态行 StatusLine（用户显式配置最高）
/// &gt; 上下文余量告警 ContextWarning（M8-7 — Critical error / Warning warning）&gt; 动态通知
/// <see cref="ReplNotifications.Current"/>（dim）&gt; 静态 <see cref="FooterState.Notification"/>（dim）
/// &gt; TokenWarning（Ok dim / Low warning 色）。高度随活跃来源数增长。
/// 注意：paddingX=2 留白由 REPL 组装层负责（frame.X 从 col 2 起），本组件只渲染内容。
/// </summary>
public sealed class FooterBar
{
    /// <summary>窄屏阈值（TASK069 N3 — 基准 Notifications.tsx:175 columns&lt;80 布局切换）。</summary>
    public const int NarrowScreenColumns = 80;

    /// <summary>上下文用量块条开关（TASK418 — 0 = 不渲染块条，footer 文本/高度逐字节等于现状）。</summary>
    private static readonly int ContextMeterEnabled = TuiParams.GetInt("Footer.ContextMeter");

    /// <summary>通知分级视觉开关（TASK418 — 0 = 通知统一 dim，无前缀符号）。</summary>
    private static readonly int PriorityColorEnabled = TuiParams.GetInt("ReplNotifications.PriorityColor");

    /// <summary>块条格数（TASK418 用量条宽度）。</summary>
    private static readonly int MeterCells = 10;

    /// <summary>footer 高度（列宽无关 — 1 行模式行 + 右列堆叠行数）。</summary>
    public int MeasureHeight(FooterState state) => 1 + RightRowCount(state);

    /// <summary>footer 高度（窄屏感知 — TASK069 N3）：窄屏（&lt;80 列）时 LoginError 独立行堆叠
    ///（对齐基准右列上下堆叠 — 左右同行互挤覆盖消除），高度 +1。</summary>
    public int MeasureHeight(FooterState state, int cols) =>
        MeasureHeight(state) + (IsNarrowLoginRow(state, cols) ? 1 : 0);

    /// <summary>窄屏且存在登录错误 → LoginError 单独占一行（不做右对齐同行渲染）。</summary>
    private static bool IsNarrowLoginRow(FooterState state, int cols) =>
        cols < NarrowScreenColumns && state.LoginError is not null;

    /// <summary>渲染状态栏（frame 高度须 ≥ MeasureHeight）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme, FooterState state)
    {
        RenderLeftSide(screen, frame with { Height = 1 }, theme, state);
        var rowOffset = 0;
        if (IsNarrowLoginRow(state, frame.Width))
        {
            // TASK069 N3 — 窄屏 LoginError 独立行（不再行 1 右对齐与模式串互挤覆盖）
            rowOffset = 1;
            RenderRightAligned(screen, frame.Y + rowOffset, frame, state.LoginError, theme.Error);
        }
        else
        {
            RenderRightAligned(screen, frame.Y, frame, state.LoginError, theme.Error);
        }

        // TASK069 N2 — 右列多行堆叠（基准 Notifications.tsx column）：每个活跃来源各自一行，互不覆盖
        var row = frame.Y + rowOffset + 1;
        foreach (var entry in RightRows(state, theme))
        {
            if (entry.IsContextMeter)
            {
                RenderContextMeter(screen, row, frame, state, theme);
            }
            else
            {
                RenderAlignedRow(screen, row, frame, entry.Text, entry.Foreground, entry.Align);
            }
            row++;
        }
    }

    /// <summary>右列堆叠行数（高度用 — 与 <see cref="RightRows"/> 同源判定）。</summary>
    private static int RightRowCount(FooterState state) =>
        (IsBlank(state.StatusLine) ? 0 : 1)
        + (IsBlank(state.ContextWarning) ? 0 : 1)
        + (IsContextMeterVisible(state) ? 1 : 0)
        + (IsBlank(state.Notifications?.Current) ? 0 : 1)
        + (IsBlank(state.Notification) ? 0 : 1)
        + (IsBlank(state.Tokens?.Warning.Text) ? 0 : 1)
        + (state.BackgroundRunningCount > 0 ? 1 : 0)
        + (state.SessionCostUsd is null ? 0 : 1);

    /// <summary>空/缺省来源不占行（null 或空串一视同仁）。</summary>
    private static bool IsBlank(string? text) => text is not { Length: > 0 };

    /// <summary>右列堆叠行投影（文本行 / 上下文用量块条行 — 块条走 <see cref="RenderContextMeter"/> 分段着色）。
    /// 仅自定义状态行携带对齐方式，其余来源恒右对齐（旧行为）。</summary>
    private sealed record FooterRow(string? Text, Color? Foreground, StatusLineAlign Align, bool IsContextMeter)
    {
        /// <summary>普通文本行（前景色 null = dim）。</summary>
        public static FooterRow Line(string? text, Color? foreground, StatusLineAlign align = StatusLineAlign.Right) => new(text, foreground, align, false);

        /// <summary>上下文用量块条行（文本由专用渲染器组装）。</summary>
        public static FooterRow Meter() => new(null, null, StatusLineAlign.Right, true);
    }

    /// <summary>右列堆叠行（自上而下按优先级 — TASK069 N2 多源并行显示）：自定义状态行
    /// &gt; 上下文告警（持续态 — 通知 12s 超时自然消亡，告警持续到余量回升）&gt; 上下文用量块条
    /// &gt; 动态通知 &gt; 静态通知 &gt; Token 警告文本。</summary>
    private static IReadOnlyList<FooterRow> RightRows(FooterState state, Theme theme)
    {
        var rows = new List<FooterRow>(7);
        if (state.StatusLine is { Length: > 0 } statusLine)
        {
            rows.Add(FooterRow.Line(statusLine, null, state.StatusLineAlignment));
        }

        if (state.ContextWarning is { Length: > 0 } contextWarning)
        {
            rows.Add(FooterRow.Line(contextWarning, ContextWarningColor(theme, state.ContextWarningLevel)));
        }

        if (IsContextMeterVisible(state))
        {
            rows.Add(FooterRow.Meter());
        }

        if (state.Notifications is { } notifications && notifications.Current is { Length: > 0 } current)
        {
            var (text, foreground) = StyleNotification(current, notifications.CurrentPriority, theme);
            rows.Add(FooterRow.Line(text, foreground));
        }

        if (state.Notification is { Length: > 0 } notification)
        {
            rows.Add(FooterRow.Line(notification, null));
        }

        if (state.Tokens?.Warning.Text is { Length: > 0 } tokenWarning)
        {
            // 独立行后 TokenWarning 自身决定色（Low 琥珀 / Ok dim）— 不再受上方来源挤占影响
            rows.Add(FooterRow.Line(tokenWarning, state.Tokens?.Warning.Level == TokenWarningLevel.Low ? theme.Warning : null));
        }

        if (state.BackgroundRunningCount > 0)
        {
            rows.Add(FooterRow.Line($"后台任务 {state.BackgroundRunningCount} 个运行中", null));
        }

        if (state.SessionCostUsd is { } costUsd)
        {
            rows.Add(FooterRow.Line($"费用 {FooterState.FormatCost(costUsd)}", null));
        }

        return rows;
    }

    /// <summary>上下文用量块条可见条件（TASK418 开关开 + 有已用百分比数据；告警行在位时退让，避免两份上下文信息同屏）。</summary>
    private static bool IsContextMeterVisible(FooterState state) =>
        ContextMeterEnabled != 0
        && state.ContextUsedPercent is { } used and >= 0 and <= 100
        && state.ContextWarningLevel == ContextAlertLevel.None;

    /// <summary>通知分级视觉（TASK418 — 开关开：Immediate 错误色 ⚠ 前缀 / High 警告色 ✦ 前缀；
    /// Medium/Low 保持 dim；开关关或无优先级 = 原样 dim，xN 折叠后缀不动）。</summary>
    private static (string Text, Color? Foreground) StyleNotification(string text, NotificationPriority? priority, Theme theme)
    {
        if (PriorityColorEnabled != 0 && priority is { } level)
        {
            switch (level)
            {
                case NotificationPriority.Immediate:
                    return ($"⚠ {text}", theme.Error);
                case NotificationPriority.High:
                    return ($"✦ {text}", theme.Warning);
            }
        }

        return (text, null);
    }

    /// <summary>上下文用量块条（TASK418）：10 格 █/░ + 已用百分比；≥90% error / ≥75% warning / 其余 RateLimitFill；
    /// 窄宽（整条放不下）退化为纯百分比文本。</summary>
    private static void RenderContextMeter(Screen screen, int row, Rect frame, FooterState state, Theme theme)
    {
        if (state.ContextUsedPercent is not { } used)
        {
            return;
        }

        var percentText = $"{used}%";
        var (filled, empty) = MeterBar(used);
        var totalWidth = RuneWidth.OfText(filled) + RuneWidth.OfText(empty) + 1 + RuneWidth.OfText(percentText);
        if (totalWidth > frame.Width)
        {
            RenderRightAligned(screen, row, frame, percentText, null);
            return;
        }

        var barColor = MeterColor(theme, used);
        var fillStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = barColor });
        var emptyStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.RateLimitEmpty });
        var col = frame.Right - totalWidth;
        col = screen.WriteText(row, col, filled, fillStyle, frame.Right);
        col = screen.WriteText(row, col, empty, emptyStyle, frame.Right);
        col = screen.WriteText(row, col, " ", emptyStyle, frame.Right);
        screen.WriteText(row, col, percentText, fillStyle, frame.Right);
    }

    /// <summary>块条分段（已用格 █ / 剩余格 ░；格数 <see cref="MeterCells"/>）。</summary>
    private static (string Filled, string Empty) MeterBar(int used)
    {
        var filled = Math.Clamp((int)Math.Round(used / 100.0 * MeterCells, MidpointRounding.AwayFromZero), 0, MeterCells);
        return (new string('█', filled), new string('░', MeterCells - filled));
    }

    /// <summary>块条色阶（按已用百分比：告急 error / 不足 warning / 常态 RateLimitFill）。</summary>
    private static Color MeterColor(Theme theme, int used) => used switch
    {
        >= 90 => theme.Error,
        >= 75 => theme.Warning,
        _ => theme.RateLimitFill,
    };

    /// <summary>告警级别 → 前景色（None 防御性回落 warning 色 — Driver 保证 text null ⟺ level None）。</summary>
    private static Color ContextWarningColor(Theme theme, ContextAlertLevel level) => level switch
    {
        ContextAlertLevel.Critical => theme.Error,
        _ => theme.Warning,
    };

    /// <summary>行 1 左侧：vim INSERT 指示（优先前置）+ 模式指示（标准模式快捷键提示 / 激活模式串 + 尾缀提示）。</summary>
    private static void RenderLeftSide(Screen screen, Rect frame, Theme theme, FooterState state)
    {
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
        // TASK066 板块 E 连线 E3 — vim INSERT 指示（基准 PromptInputFooterLeftSide.tsx:170/191/216）：
        // isVimModeEnabled() && vimMode === "INSERT" 时 dim "-- INSERT --" 置于左侧最前
        //（gap=1 空格与模式指示并列 — ModeIndicator 本体照常渲染）；NORMAL 态 VimMode null
        // 不渲染（零变化）；showVim 抑制标准模式 hint（:197 !suppressHint && !showVim —
        // "? 查看快捷键"/"esc 打断" 不显示 — INSERT 态 Esc 语义已是切模式，打断提示反而误导）
        var col = frame.X;
        if (state.VimMode is { } vimIndicator)
        {
            col = screen.WriteText(frame.Y, col, vimIndicator, dim, frame.Right);
            col = screen.WriteText(frame.Y, col, " ", dim, frame.Right);
        }

        if (state.Mode == PermissionMode.Auto)
        {
            if (state.ModalDialogActive)
            {
                return;
            }

            if (state.ScrollHint is { Length: > 0 } scrollHint)
            {
                if (state.VimMode is null)
                {
                    screen.WriteText(frame.Y, frame.X, scrollHint, dim, frame.Right);
                }

                return;
            }

            if (state.InputMode == InputMode.Bash)
            {
                col = screen.WriteText(frame.Y, col, "! bash 模式", dim, frame.Right);
                if (state.VimMode is null)
                {
                    screen.WriteText(frame.Y, col, " · Enter 执行 · Esc 返回", dim, frame.Right);
                }

                return;
            }

            if (state.VimMode is null)
            {
                screen.WriteText(frame.Y, frame.X, state.Busy ? "esc 打断" : "? 查看快捷键", dim, frame.Right);
            }

            return;
        }

        var modeStyle = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = PermissionModeInfo.ColorOf(state.Mode, theme) }));
        col = screen.WriteText(frame.Y, col, $"{PermissionModeInfo.Symbol(state.Mode)} {PermissionModeInfo.Title(state.Mode)} 已开启", modeStyle, frame.Right);
        col = screen.WriteText(frame.Y, col, "（shift+tab 切换）", dim, frame.Right);
        // 模态对话框打开时 Esc 属于对话框（取消/拒绝），不再展示易误解的「esc 打断」
        var suffix = state.ModalDialogActive ? null
            : state.ScrollHint is { Length: > 0 } suffixScrollHint ? suffixScrollHint
            : state.InputMode == InputMode.Bash ? "! bash 模式"
            : state.Busy ? "esc 打断" : state.AgentsHint;
        if (suffix is not null)
        {
            col = screen.WriteText(frame.Y, col, Figures.MiddotSeparator, dim, frame.Right);
            screen.WriteText(frame.Y, col, suffix, dim, frame.Right);
        }
    }

    /// <summary>右对齐写入一行文本（foreground 前景色 / null = dim，右端贴 frame.Right）。</summary>
    private static void RenderRightAligned(Screen screen, int row, Rect frame, string? text, Color? foreground)
    {
        if (text is null)
        {
            return;
        }

        var style = screen.Styles.GetOrAdd(foreground is { } color
            ? new TextStyle { Foreground = color }
            : TuiTypography.Secondary(new TextStyle { Dim = true }));
        var width = RuneWidth.OfText(text);
        var col = Math.Max(frame.X, frame.Right - width);
        screen.WriteText(row, col, text, style, frame.Right);
    }

    /// <summary>按对齐方式写入一行文本（foreground 前景色 / null = dim；spread 段均布，其余单段对齐）。</summary>
    private static void RenderAlignedRow(Screen screen, int row, Rect frame, string? text, Color? foreground, StatusLineAlign align)
    {
        if (text is null)
        {
            return;
        }

        var style = screen.Styles.GetOrAdd(foreground is { } color
            ? new TextStyle { Foreground = color }
            : TuiTypography.Secondary(new TextStyle { Dim = true }));
        foreach (var (segment, col) in StatusLineRowLayout.Layout(text, align, frame.X, frame.Right))
        {
            screen.WriteText(row, col, segment, style, frame.Right);
        }
    }
}
