namespace NativeTui.Core.Repl;

/// <summary>
/// 底部状态栏 — 像素级对齐基准 PromptInputFooter（row + space-between + paddingX=2），文案汉化：
/// 行 1（模式行）左侧：激活模式 `{symbol} {中文标题} 已开启`（模式色）+dim `（shift+tab 切换）`
/// + busy dim ` · esc 打断`（U+00B7）/ 非 busy 且有 agents 提示 dim ` · {AgentsHint}`；
/// 标准模式（引擎默认 auto）dim `? 查看快捷键`（busy 时 `esc 打断`）；
/// 模式行右侧为浮层槽：动态通知 <see cref="ReplNotifications.Current"/> 与静态
/// <see cref="FooterState.Notification"/>（dim）右对齐叠在本行右侧，不占常驻行。
/// 常驻右侧行（高度计数）自上而下：自定义状态行 StatusLine（用户显式配置最高）
/// &gt; 上下文余量告警 ContextWarning（M8-7 — Critical error / Warning warning）
/// &gt; 上下文用量块条 + 会话费用合并行 &gt; TokenWarning（Ok dim / Low warning 色）
/// &gt; 后台任务运行中计数。
/// TASK428 P0-1：动态/静态通知均为浮层来源，不参与 <see cref="MeasureHeight"/>（及 ReplView
/// TailHeightOf/ChromeHeight 高度链）— toast 出现/消失不再撑高或收窄 footer，输入框顶边框与
/// footer 基线保持不动。注意：paddingX=2 留白由 REPL 组装层负责（frame.X 从 col 2 起），本组件只渲染内容。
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

    /// <summary>页脚收敛开关（Footer.Compact — TASK428：1 = 块条/百分比与费用合并一行；0 = 回退旧两行（费用单独成行））。</summary>
    private readonly int _compactLayout = TuiParams.GetInt("Footer.Compact");

    /// <summary>footer 高度（列宽无关 — 1 行模式行 + 常驻右列堆叠行数；浮层通知不计数）。</summary>
    public int MeasureHeight(FooterState state) => 1 + ResidentRowCount(state);

    /// <summary>footer 高度（窄屏感知 — TASK069 N3）：窄屏（&lt;80 列）LoginError 独立行堆叠
    ///（对齐基准右列上下堆叠 — 左右同行互挤覆盖消除），高度 +1。</summary>
    public int MeasureHeight(FooterState state, int cols) =>
        MeasureHeight(state) + (IsNarrowLoginRow(state, cols) ? 1 : 0);

    /// <summary>窄屏且存在登录错误 → LoginError 单独占一行（不做右对齐同行渲染）。</summary>
    private static bool IsNarrowLoginRow(FooterState state, int cols) =>
        cols < NarrowScreenColumns && state.LoginError is not null;

    /// <summary>渲染状态栏（frame 高度须 ≥ MeasureHeight）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme, FooterState state)
    {
        var overlay = ResolveOverlay(state, theme);
        var rowOffset = 0;
        var overlayRight = frame.Right;
        if (IsNarrowLoginRow(state, frame.Width))
        {
            // TASK069 N3 — 窄屏 LoginError 独立行（不再行 1 右对齐与模式串互挤覆盖）
            rowOffset = 1;
            RenderRightAligned(screen, frame.Y + rowOffset, frame, state.LoginError, theme.Error);
        }
        else if (state.LoginError is { Length: > 0 } loginError)
        {
            // 宽屏 LoginError 占模式行最右；浮层槽贴其左侧排布（门禁态优先，通知不覆盖未登录提示）。
            var loginWidth = RuneWidth.OfText(loginError);
            var loginCol = Math.Max(frame.X, frame.Right - loginWidth);
            RenderRightAligned(screen, frame.Y, frame, loginError, theme.Error, loginCol + loginWidth);
            overlayRight = loginCol - 1;
        }

        // TASK428 P2-8 — 60 列退化：动态 toast 优先占用右侧（左侧模式串按右缘干净截断，不 mid-glyph 覆盖）；
        // 静态配置引导仅在完整放得下且与左侧留 1 列间距时显示，窄屏空间不足直接隐藏（不挤占模式串）。
        var overlayLeft = overlay is { } candidate
            ? Math.Max(frame.X, overlayRight - RuneWidth.OfText(candidate.Text))
            : overlayRight;
        var leftLimit = overlay is { IsStatic: false }
            ? (overlayLeft > frame.X ? overlayLeft - 1 : frame.X)
            : frame.Right;
        var compactLeft = overlay is { IsStatic: false } && frame.Width < NarrowScreenColumns;
        var leftEnd = RenderLeftSide(screen, frame with { Height = 1 }, theme, state, leftLimit, compactLeft);

        // 常驻右列多行堆叠（每个活跃来源各自一行，互不覆盖）
        var row = frame.Y + rowOffset + 1;
        foreach (var entry in ResidentRows(state, theme))
        {
            if (entry.IsMeterCost)
            {
                RenderMeterCostRow(screen, row, frame, entry.IncludeCost ? state : state with { SessionCostUsd = null }, theme);
            }
            else
            {
                RenderAlignedRow(screen, row, frame, entry.Text, entry.Foreground, entry.Align);
            }

            row++;
        }

        // 浮层槽（TASK428 P0-1）：叠在模式行右侧；宽屏 LoginError 在位时贴其左侧，窄屏占模式行右侧。
        if (overlay is { } drawn && (!drawn.IsStatic || leftEnd + 1 <= overlayLeft))
        {
            RenderRightAligned(screen, frame.Y, frame, drawn.Text, drawn.Foreground, overlayRight);
        }
    }

    /// <summary>常驻右列堆叠行数（高度用 — 与 <see cref="ResidentRows"/> 同源判定；浮层通知不计数）。</summary>
    private int ResidentRowCount(FooterState state) =>
        (IsBlank(state.StatusLine) ? 0 : 1)
        + (IsBlank(state.ContextWarning) ? 0 : 1)
        + MeterCostRowCount(state)
        + (IsBlank(state.Tokens?.Warning.Text) ? 0 : 1)
        + (state.BackgroundRunningCount > 0 ? 1 : 0);

    /// <summary>块条/费用常驻行数（TASK428 Footer.Compact=1 合并 1 行；=0 且块条+费用并存时回退旧 2 行）。</summary>
    private int MeterCostRowCount(FooterState state)
    {
        if (!HasMeterOrCost(state))
        {
            return 0;
        }

        return _compactLayout == 0 && IsContextMeterVisible(state) && state.SessionCostUsd is not null ? 2 : 1;
    }

    /// <summary>空/缺省来源不占行（null 或空串一视同仁）。</summary>
    private static bool IsBlank(string? text) => text is not { Length: > 0 };

    /// <summary>块条/费用合并行可见条件（块条有数据 或 会话累计费用已上报）。</summary>
    private static bool HasMeterOrCost(FooterState state) =>
        IsContextMeterVisible(state) || state.SessionCostUsd is not null;

    /// <summary>常驻右列堆叠行投影（文本行 / 上下文块条+费用合并行 — 合并行走 <see cref="RenderMeterCostRow"/> 分段着色）。
    /// 仅自定义状态行携带对齐方式，其余来源恒右对齐（旧行为）。</summary>
    private sealed record FooterRow(string? Text, Color? Foreground, StatusLineAlign Align, bool IsMeterCost, bool IncludeCost)
    {
        /// <summary>普通文本行（前景色 null = dim）。</summary>
        public static FooterRow Line(string? text, Color? foreground, StatusLineAlign align = StatusLineAlign.Right) => new(text, foreground, align, false, false);

        /// <summary>上下文块条+费用合并行（文本由专用渲染器组装）。</summary>
        public static FooterRow MeterCost(bool includeCost = true) => new(null, null, StatusLineAlign.Right, true, includeCost);
    }

    /// <summary>常驻右列堆叠行（自上而下按优先级 — TASK069 N2 多源并行显示）：自定义状态行
    /// &gt; 上下文告警（持续态 — 通知 12s 超时自然消亡，告警持续到余量回升）&gt; 块条+费用合并行
    /// &gt; Token 警告文本 &gt; 后台任务计数。</summary>
    private IReadOnlyList<FooterRow> ResidentRows(FooterState state, Theme theme)
    {
        var rows = new List<FooterRow>(5);
        if (state.StatusLine is { Length: > 0 } statusLine)
        {
            rows.Add(FooterRow.Line(statusLine, null, state.StatusLineAlignment));
        }

        if (state.ContextWarning is { Length: > 0 } contextWarning)
        {
            rows.Add(FooterRow.Line(contextWarning, ContextWarningColor(theme, state.ContextWarningLevel)));
        }

        if (HasMeterOrCost(state))
        {
            if (_compactLayout == 0 && IsContextMeterVisible(state) && state.SessionCostUsd is { } costUsd)
            {
                rows.Add(FooterRow.MeterCost(includeCost: false));
                rows.Add(FooterRow.Line($"费用 {FooterState.FormatCost(costUsd)}", null));
            }
            else
            {
                rows.Add(FooterRow.MeterCost());
            }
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

        return rows;
    }

    /// <summary>浮层候选：动态通知优先（分级着色），其次静态配置引导；不占常驻行、不进入高度链。</summary>
    private sealed record FooterOverlay(string Text, Color? Foreground, bool IsStatic);

    /// <summary>解析本帧浮层槽文本（TASK428 P0-1 / P2-8 窄屏退化）。</summary>
    private static FooterOverlay? ResolveOverlay(FooterState state, Theme theme)
    {
        if (state.Notifications is { } notifications && notifications.Current is { Length: > 0 } current)
        {
            var (text, foreground) = StyleNotification(current, notifications.CurrentPriority, theme);
            return new FooterOverlay(text, foreground, false);
        }

        if (state.Notification is { Length: > 0 } notification)
        {
            return new FooterOverlay(notification, null, true);
        }

        return null;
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

    /// <summary>上下文块条 + 会话费用合并行（TASK428 P2-8 — 同一行右对齐：`██████████░░ 9% · 费用 $0.1001`）。
    /// 分段着色：块条/百分比按用量色阶，费用段 dim；窄宽退化顺序：完整（块条+百分比+费用）→ 去块条（百分比+费用）
    /// → 仅百分比；块条不可见时费用单独成行。</summary>
    private static void RenderMeterCostRow(Screen screen, int row, Rect frame, FooterState state, Theme theme)
    {
        var meterVisible = IsContextMeterVisible(state);
        var costText = state.SessionCostUsd is { } costUsd ? $"费用 {FooterState.FormatCost(costUsd)}" : null;
        if (!meterVisible || state.ContextUsedPercent is not { } used)
        {
            // 告警在位 / 无用量数据时费用单独成行（dim 右对齐）。
            RenderRightAligned(screen, row, frame, costText, null);
            return;
        }

        var percentText = $"{used}%";
        var fillColor = MeterColor(theme, used);
        var fillStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = fillColor });
        var emptyStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.RateLimitEmpty });
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));

        var (filled, empty) = MeterBar(used);
        var barWidth = MeterCells;
        var percentWidth = RuneWidth.OfText(percentText);
        var costWidth = costText is null ? 0 : RuneWidth.OfText(costText);
        var sepWidth = costText is null ? 0 : RuneWidth.OfText(Figures.MiddotSeparator);

        // 完整形态：块条 + 空格 + 百分比（+ 分隔 + 费用）
        var fullWidth = barWidth + 1 + percentWidth + sepWidth + costWidth;
        if (fullWidth <= frame.Width && (costText is null || sepWidth + costWidth > 0))
        {
            var col = frame.Right - fullWidth;
            col = screen.WriteText(row, col, filled, fillStyle, frame.Right);
            col = screen.WriteText(row, col, empty, emptyStyle, frame.Right);
            col = screen.WriteText(row, col, " ", emptyStyle, frame.Right);
            col = screen.WriteText(row, col, percentText, fillStyle, frame.Right);
            if (costText is not null)
            {
                col = screen.WriteText(row, col, Figures.MiddotSeparator, dim, frame.Right);
                screen.WriteText(row, col, costText, dim, frame.Right);
            }
            return;
        }

        // 窄宽退化：去块条 → 百分比 + 费用；仍超宽 → 仅百分比（旧块条退化口径）。
        var percentCostWidth = percentWidth + sepWidth + costWidth;
        if (costText is not null && percentCostWidth <= frame.Width)
        {
            var col = frame.Right - percentCostWidth;
            col = screen.WriteText(row, col, percentText, fillStyle, frame.Right);
            col = screen.WriteText(row, col, Figures.MiddotSeparator, dim, frame.Right);
            screen.WriteText(row, col, costText, dim, frame.Right);
            return;
        }

        RenderRightAligned(screen, row, frame, percentText, fillColor);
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
    private static int RenderLeftSide(Screen screen, Rect frame, Theme theme, FooterState state, int rightLimit, bool compact = false)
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
            col = screen.WriteText(frame.Y, col, vimIndicator, dim, rightLimit);
            col = screen.WriteText(frame.Y, col, " ", dim, rightLimit);
        }

        if (state.Mode == PermissionMode.Auto)
        {
            if (state.ModalDialogActive)
            {
                return frame.X;
            }

            if (state.ScrollHint is { Length: > 0 } scrollHint)
            {
                if (state.VimMode is null)
                {
                    col = screen.WriteText(frame.Y, frame.X, scrollHint, dim, rightLimit);
                }

                return col;
            }

            if (state.InputMode == InputMode.Bash)
            {
                col = screen.WriteText(frame.Y, col, "! bash 模式", dim, rightLimit);
                if (state.VimMode is null)
                {
                    col = screen.WriteText(frame.Y, col, " · Enter 执行 · Esc 返回", dim, rightLimit);
                }

                return col;
            }

            if (state.VimMode is null)
            {
                col = screen.WriteText(frame.Y, frame.X, state.Busy ? "esc 打断" : "? 查看快捷键", dim, rightLimit);
            }

            return col;
        }

        var modeStyle = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = PermissionModeInfo.ColorOf(state.Mode, theme) }));
        col = screen.WriteText(frame.Y, col, $"{PermissionModeInfo.Symbol(state.Mode)} {PermissionModeInfo.Title(state.Mode)} 已开启", modeStyle, rightLimit);
        if (compact)
        {
            return col;
        }

        col = screen.WriteText(frame.Y, col, "（shift+tab 切换）", dim, rightLimit);
        // 模态对话框打开时 Esc 属于对话框（取消/拒绝），不再展示易误解的「esc 打断」
        var suffix = state.ModalDialogActive ? null
            : state.ScrollHint is { Length: > 0 } suffixScrollHint ? suffixScrollHint
            : state.InputMode == InputMode.Bash ? "! bash 模式"
            : state.Busy ? "esc 打断" : state.AgentsHint;
        if (suffix is not null)
        {
            col = screen.WriteText(frame.Y, col, Figures.MiddotSeparator, dim, rightLimit);
            col = screen.WriteText(frame.Y, col, suffix, dim, rightLimit);
        }

        return col;
    }

    /// <summary>右对齐写入一行文本（foreground 前景色 / null = dim，右端贴 <paramref name="rightBound"/>）。</summary>
    private static void RenderRightAligned(Screen screen, int row, Rect frame, string? text, Color? foreground, int rightBound)
    {
        if (text is null)
        {
            return;
        }

        var width = RuneWidth.OfText(text);
        var col = Math.Max(frame.X, rightBound - width);
        var style = screen.Styles.GetOrAdd(foreground is { } color
            ? new TextStyle { Foreground = color }
            : TuiTypography.Secondary(new TextStyle { Dim = true }));
        screen.WriteText(row, col, text, style, rightBound);
    }

    /// <summary>右对齐写入一行文本（右端贴 frame.Right）。</summary>
    private static void RenderRightAligned(Screen screen, int row, Rect frame, string? text, Color? foreground)
    {
        RenderRightAligned(screen, row, frame, text, foreground, frame.Right);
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
