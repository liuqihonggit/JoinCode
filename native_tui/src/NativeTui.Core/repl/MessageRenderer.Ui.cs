namespace NativeTui.Core.Repl;

public static partial class MessageRenderer
{
    /// <summary>渲染权限对话框顶边框 — 整行 ─ 前景 permission 色（基准 borderStyle=round 无角，仅 top，全宽）。</summary>
    public static void RenderPermissionBorder(Screen screen, Rect frame, Theme theme)
    {
        var border = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Permission });
        for (var col = frame.X; col < frame.Right; col++)
        {
            screen[frame.Y, col] = new Cell(new Rune('─'), border, CellWidth.Default);
        }
    }

    /// <summary>TASK418 — 命中字符加粗高亮开关（1 = 命中字符在原有前景上叠加 Bold，不改色；0 = 整行原样）。
    /// 读取属性（非缓存字段），运行期环境变量覆盖可即时生效。</summary>
    internal static bool MatchBoldHighlightEnabled => TuiParams.GetInt("Picker.MatchBoldHighlight") == 1;

    /// <summary>TASK418 — 焦点行整行背景条开关（1 = 铺 theme.SelectionBg；0 = 仅前景色）。
    /// 读取属性（非缓存字段），运行期环境变量覆盖可即时生效。</summary>
    internal static bool FocusRowBackgroundEnabled => TuiParams.GetInt("Picker.FocusRowBackground") == 1;

    /// <summary>TASK422 — 选择器/对话框内部左右 padding 列数（0 = 旧全出血布局；读 <see cref="TuiSpacing.DialogPaddingX"/>）。</summary>
    internal static int DialogPadX => TuiSpacing.DialogPaddingX;

    /// <summary>TASK423 — 阻塞式对话框/选择器长文本折行开关（1 = 描述句/题干/选项标签/关键提示/模型描述/列表关键文本按可用列宽折行并同步测高；0 = 旧单行右缘裁剪）。
    /// 读取属性（非缓存字段），运行期环境变量覆盖可即时生效。</summary>
    internal static bool WrapLongTextEnabled => TuiParams.GetInt("Dialog.WrapLongText") == 1;

    /// <summary>TASK418 — 焦点行整行铺 SelectionBg 背景（frame.X..Right-1 空白单元同底色；返回背景样式 id）。</summary>
    internal static int FillPickerRowBackground(Screen screen, Rect frame, Theme theme)
    {
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = theme.SelectionBg });
        for (var col = frame.X; col < frame.Right; col++)
        {
            screen[frame.Y, col] = new Cell(new Rune(' '), fill, CellWidth.Default);
        }

        return fill;
    }

    /// <summary>TASK418 — 基础样式叠加焦点行背景（前景/修饰保持不变，仅加 SelectionBg 底色）。</summary>
    internal static TextStyle PickerRowStyle(Theme theme, TextStyle baseStyle) =>
        baseStyle with { Background = theme.SelectionBg };

    /// <summary>
    /// TASK418 — 逐段写出可高亮文本：开关开时命中字符在 baseStyle 上叠加 Bold，未命中段按 baseStyle；
    /// 开关关或无命中位置时整行按 baseStyle（旧行为）。宽字符按 rune 分段，写出字符序列与原文一致。
    /// </summary>
    /// <param name="screen">帧缓冲。</param>
    /// <param name="frame">行 frame（高度 1）。</param>
    /// <param name="col">起始列。</param>
    /// <param name="text">待写文本（已按显示宽截断）。</param>
    /// <param name="matchPositions">命中字符 UTF-16 索引（FuzzyMatcher 位置 / 子串区间）；null/空 = 无高亮。</param>
    /// <param name="baseStyle">基础样式（前景 / Dim 等沿用现状）。</param>
    /// <param name="rightBound">右界（exclusive）。</param>
    /// <returns>下一个可写列。</returns>
    internal static int WritePickerMatchSegments(
        Screen screen, Rect frame, int col, string text,
        IReadOnlyList<int>? matchPositions, TextStyle baseStyle, int rightBound)
    {
        var matched = MatchBoldHighlightEnabled && matchPositions is { Count: > 0 }
            ? new HashSet<int>(matchPositions)
            : null;
        var baseId = screen.Styles.GetOrAdd(baseStyle);
        var boldId = matched is null ? baseId : screen.Styles.GetOrAdd(baseStyle with { Bold = true });

        var index = 0;
        var start = 0;
        var inMatch = false;
        while (index < text.Length)
        {
            RuneWidth.DecodeRune(text, index, out var consumed);
            var isMatch = matched is not null && matched.Contains(index);
            if (isMatch != inMatch)
            {
                col = WriteSegment(screen, frame.Y, col, text, start, index, inMatch ? boldId : baseId, rightBound);
                start = index;
                inMatch = isMatch;
            }

            index += consumed;
        }

        return WriteSegment(screen, frame.Y, col, text, start, index, inMatch ? boldId : baseId, rightBound);
    }

    /// <summary>写出一段 [start, end) 子串（空段 no-op）；返回下一个可写列。</summary>
    private static int WriteSegment(Screen screen, int row, int col, string text, int start, int end, int styleId, int rightBound)
    {
        if (end <= start)
        {
            return col;
        }

        return screen.WriteText(row, col, text.AsSpan(start, end - start), styleId, rightBound);
    }

    /// <summary>渲染权限对话框标题行 — 1 空格缩进 + bold permission 色（基准 PermissionRequestTitle）。</summary>
    public static void RenderPermissionTitle(Screen screen, Rect frame, Theme theme, string title)
    {
        var style = screen.Styles.GetOrAdd(new TextStyle { Bold = true, Foreground = theme.Permission });
        screen.WriteText(frame.Y, frame.X, $" {title}", style, frame.Right);
    }

    /// <summary>渲染权限工具行 — 3 空格缩进（外 1 + 内 2 paddingX 累计）+ bold 工具名 + 默认样式 (描述参数)。</summary>
    public static void RenderPermissionToolLine(Screen screen, Rect frame, Theme theme, string toolName)
    {
        var bold = screen.Styles.GetOrAdd(new TextStyle { Bold = true });
        screen.WriteText(frame.Y, frame.X, "   ", 0, frame.Right);
        screen.WriteText(frame.Y, frame.X + 3, toolName, bold, frame.Right);
    }

    /// <summary>渲染权限描述行 — 3 空格缩进整行 dim。</summary>
    public static void RenderPermissionDescription(Screen screen, Rect frame, Theme theme, string description)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, $"   {description}", dim, frame.Right);
    }

    /// <summary>渲染权限问题行 — 1 空格缩进默认样式（基准 PermissionPrompt 固定文案）。</summary>
    public static void RenderPermissionQuestion(Screen screen, Rect frame, Theme theme)
    {
        screen.WriteText(frame.Y, frame.X, " 是否允许执行？", 0, frame.Right);
    }

    /// <summary>
    /// 渲染权限选项行（基准 CustomSelect compact + ListItem）：
    /// 焦点 = ❯ suggestion + gap 1 + "N. " dim + label suggestion；非焦点 = 空格 indicator + gap 1 + "N. " dim + label 默认。
    /// </summary>
    public static void RenderPermissionOption(Screen screen, Rect frame, Theme theme, int index, string label, bool focused)
    {
        if (focused)
        {
            var suggestion = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Suggestion });
            var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
            screen[frame.Y, frame.X] = new Cell(new Rune('❯'), suggestion, CellWidth.Default);
            screen.WriteText(frame.Y, frame.X + 1, $" ", dim, frame.Right);
            screen.WriteText(frame.Y, frame.X + 2, $"{index + 1}. ", dim, frame.Right);
            screen.WriteText(frame.Y, frame.X + 5, label, suggestion, frame.Right);
            return;
        }

        var plain = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, $"  {index + 1}. ", plain, frame.Right);
        screen.WriteText(frame.Y, frame.X + 5, label, 0, frame.Right);
    }

    /// <summary>渲染权限取消提示行 — 1 空格缩进 dim（中文界面统一为「Esc 取消」）。</summary>
    public static void RenderPermissionEscHint(Screen screen, Rect frame, Theme theme)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, " Esc 取消", dim, frame.Right);
    }

    /// <summary>渲染模型选择器标题行 — 1 空格缩进 + bold permission 色（M7-6，基准 "Select model" remember bold）。
    /// TASK422：整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    public static void RenderModelTitle(Screen screen, Rect frame, Theme theme, string title)
    {
        var pad = DialogPadX;
        var style = screen.Styles.GetOrAdd(new TextStyle { Bold = true, Foreground = theme.Permission });
        screen.WriteText(frame.Y, frame.X + pad, $" {title}", style, frame.Right - pad);
    }

    /// <summary>渲染模型选择器副标题行 — 1 空格缩进整行 dim（基准 "Switch between Claude models..."）。
    /// TASK422：整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    public static void RenderModelSubtitle(Screen screen, Rect frame, Theme theme, string subtitle)
    {
        var pad = DialogPadX;
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X + pad, $" {subtitle}", dim, frame.Right - pad);
    }

    /// <summary>
    /// 渲染模型列表行（M7-6，基准 CustomSelect + ListItem）：
    /// 焦点 = ❯ suggestion + "N. " dim + 名称 suggestion + 当前项尾 ✓ success；
    /// 非焦点 = 空格指示 + "N. " dim + 名称默认样式（当前项尾 ✓ success 恒显）。
    /// TASK418：焦点行整行铺 SelectionBg 背景；matchPositions 非空时命中字符叠加 Bold。
    /// </summary>
    public static void RenderModelListRow(Screen screen, Rect frame, Theme theme, int index, string displayName, bool isCurrent, bool focused, IReadOnlyList<int>? matchPositions = null)
    {
        var pad = DialogPadX;
        var left = frame.X + pad;
        var right = frame.Right - pad;
        var bgOn = FocusRowBackgroundEnabled;
        if (focused)
        {
            var suggestionStyle = bgOn
                ? PickerRowStyle(theme, new TextStyle { Foreground = theme.Suggestion })
                : new TextStyle { Foreground = theme.Suggestion };
            var dimStyle = bgOn
                ? PickerRowStyle(theme, new TextStyle { Dim = true })
                : new TextStyle { Dim = true };
            var suggestion = screen.Styles.GetOrAdd(suggestionStyle);
            var dim = screen.Styles.GetOrAdd(dimStyle);
            if (bgOn)
            {
                FillPickerRowBackground(screen, frame, theme);
            }

            screen[frame.Y, left] = new Cell(new Rune('❯'), suggestion, CellWidth.Default);
            screen.WriteText(frame.Y, left + 1, $" {index + 1}. ", dim, right);
            var col = WritePickerMatchSegments(screen, frame, left + 5, displayName, matchPositions, suggestionStyle, right);
            if (isCurrent)
            {
                var successStyle = bgOn
                    ? PickerRowStyle(theme, new TextStyle { Foreground = theme.Success })
                    : new TextStyle { Foreground = theme.Success };
                var success = screen.Styles.GetOrAdd(successStyle);
                screen.WriteText(frame.Y, col, " ✓", success, right);
            }

            return;
        }

        var plain = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, left, $"  {index + 1}. ", plain, right);
        var nameCol = WritePickerMatchSegments(screen, frame, left + 5, displayName, matchPositions, new TextStyle(), right);
        if (isCurrent)
        {
            var success = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Success });
            screen.WriteText(frame.Y, nameCol, " ✓", success, right);
        }
    }

    /// <summary>渲染模型描述行 — 5 空格缩进（对齐名称行列起点）整行 dim（基准 description inactive 色）。
    /// TASK422：整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    public static void RenderModelDescription(Screen screen, Rect frame, Theme theme, string description)
    {
        var pad = DialogPadX;
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X + pad, $"     {description}", dim, frame.Right - pad);
    }

    /// <summary>渲染模型溢出行 — 1 空格缩进 dim "还有 N 条…"（基准 hiddenCount 折叠提示，中文界面不混英文）。
    /// TASK422：整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    public static void RenderModelOverflow(Screen screen, Rect frame, Theme theme, int hiddenCount)
    {
        var pad = DialogPadX;
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X + pad, $" 还有 {hiddenCount} 条…", dim, frame.Right - pad);
    }

    /// <summary>渲染模型选择器快捷键行 — 1 空格缩进 dim（基准 Byline "Enter confirm · Esc exit"）。
    /// TASK422：整体内缩 <see cref="TuiSpacing.DialogPaddingX"/> 列，右界同步收窄；pad=0 逐字节回退旧布局。</summary>
    public static void RenderModelShortcuts(Screen screen, Rect frame, Theme theme, string shortcuts)
    {
        var pad = DialogPadX;
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X + pad, $" {shortcuts}", dim, frame.Right - pad);
    }

    /// <summary>渲染模型选择器 effort 行（TASK066 D5 — 基准 ModelPicker.tsx:328 支持分支）：
    /// 1 缩进整行 dim（基准外层 Text dimColor），"○/◐/●/◉ Low|Medium|High|Max effort" +
    /// 默认档尾缀 " (default)"（基准 displayEffort === focusedDefaultEffort）+ " ← → to adjust" 调节提示。</summary>
    public static void RenderModelEffortRow(Screen screen, Rect frame, Theme theme, PickerEffortLevel level, bool isDefault)
    {
        var pad = DialogPadX;
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var defaultSuffix = isDefault ? "（默认）" : string.Empty;
        screen.WriteText(frame.Y, frame.X + pad, $" {level.ToSymbol()} {level.ToChineseName()}推理{defaultSuffix} · ← → 调节", dim, frame.Right - pad);
    }

    /// <summary>渲染模型选择器 effort 不支持行（TASK066 D5 — 基准 ModelPicker.tsx:328 else 分支）：
    /// 1 缩进整行 dim（基准 subtle 色），"○ Effort not supported for {焦点模型名}"
    ///（基准 EffortLevelIndicator effort=undefined → low 符号 ○；模型名缺省省略 for 短语）。</summary>
    public static void RenderModelEffortUnsupportedRow(Screen screen, Rect frame, Theme theme, string? focusedModelName)
    {
        var pad = DialogPadX;
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var forSuffix = string.IsNullOrEmpty(focusedModelName) ? string.Empty : $"（{focusedModelName}）";
        screen.WriteText(frame.Y, frame.X + pad, $" {PickerEffortLevel.Low.ToSymbol()} 当前模型不支持推理力度调节{forSuffix}", dim, frame.Right - pad);
    }

    /// <summary>
    /// 渲染子代理组头行（M7-7，基准 ToolUseLoader + useBlink）：
    /// ● + 空格 + 文案（"Running N {type} agents…" / "N {type} agents finished"）。
    /// 闪烁：运行中且无错时 600ms 方波 ●↔空格（基准 BLINK_INTERVAL_MS，布局不跳动 — 文案恒 X+2 起）；
    /// 错误恒亮、完成恒亮（基准 t1 = isError || !isUnresolved || isBlinking ? ● : " "）。
    /// 色：运行中 dim 默认前景（基准 isUnresolved → undefined+dimColor，优先于错误红）/ 错误 Error 红 / 完成 Success 绿。
    /// </summary>
    public static void RenderSubagentHeader(Screen screen, Rect frame, Theme theme, string text, bool isDone, bool hasError, long animTimeMs)
    {
        var isRunning = !isDone;
        var bullet = BulletChar(isRunning, hasError, animTimeMs);
        var bulletStyle = screen.Styles.GetOrAdd(BulletStyle(theme, isRunning, hasError));
        screen.WriteText(frame.Y, frame.X, $"{bullet} ", bulletStyle, frame.Right);
        screen.WriteText(frame.Y, frame.X + 2, text, 0, frame.Right);
    }

    /// <summary>渲染蜂群编队组头行：● 状态色/闪烁 + "蜂群 [formation]" + 运行/完成/失败计数 + 令牌 + 耗时 + 折叠符号。</summary>
    public static void RenderSwarmHeader(
        Screen screen, Rect frame, Theme theme, string formation,
        int running, int done, int failed, int total, int totalTokens, int elapsedMs,
        bool isActive, bool hasError, bool expanded, long animTimeMs)
    {
        var bullet = BulletChar(isActive, hasError, animTimeMs);
        var bulletStyle = screen.Styles.GetOrAdd(BulletStyle(theme, isActive, hasError));
        var bold = screen.Styles.GetOrAdd(new TextStyle { Bold = true });
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var caret = expanded ? "▾" : "▸";
        var col = screen.WriteText(frame.Y, frame.X, $"{bullet} {caret} ", bulletStyle, frame.Right);
        col = screen.WriteText(frame.Y, col, $"蜂群 [{formation}]", bold, frame.Right);

        var parts = new List<string>(5);
        if (running > 0 && total > 0)
        {
            var filled = Math.Clamp((int)Math.Round(6.0 * done / total), 0, 6);
            var bar = new string('█', filled) + new string('░', 6 - filled);
            parts.Add($"运行中 {running}/{total} [{bar}]");
        }
        if (done > 0)
        {
            parts.Add($"✓ {done}");
        }
        if (failed > 0) parts.Add($"✗ {failed}");
        if (totalTokens > 0) parts.Add($"{FormatTokens(totalTokens)} tokens");
        if (elapsedMs >= 1000) parts.Add($"{elapsedMs / 1000}s");
        var summary = parts.Count > 0 ? $" · {string.Join(" · ", parts)}" : $" · {total} 节点";
        screen.WriteText(frame.Y, col, summary, dim, frame.Right);
    }

    /// <summary>渲染蜂群单节点树形行：树前缀（含嵌套缩进）+ 状态圆点 + 角色(目标) + 活动 + 依赖 + 令牌。</summary>
    public static void RenderSwarmNodeLine(
        Screen screen, Rect frame, Theme theme, SwarmNodeSnapshot node,
        bool isLast, bool isRunning, bool isDone, bool isWaiting, bool isExpanded, long animTimeMs)
    {
        var treeStyle = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var indent = new string(' ', Math.Max(0, node.Depth) * 2);
        var branch = isLast ? "└─ " : "├─ ";
        var col = screen.WriteText(frame.Y, frame.X, indent + branch, treeStyle, frame.Right);

        var (symbol, symStyle) = isRunning
            ? (BulletChar(true, false, animTimeMs), new TextStyle { Foreground = theme.Permission, Dim = true })
            : node.IsError
                ? (Figures.MessageBullet, new TextStyle { Foreground = theme.Error })
                : isDone
                    ? (Figures.MessageBullet, new TextStyle { Foreground = theme.Success })
                    : isWaiting
                        ? ("◐", new TextStyle { Foreground = theme.Warning })
                        : ("○", new TextStyle { Dim = true });
        col = screen.WriteText(frame.Y, col, $"{symbol} ", screen.Styles.GetOrAdd(symStyle), frame.Right);

        var roleStyle = screen.Styles.GetOrAdd(new TextStyle { Bold = true });
        col = screen.WriteText(frame.Y, col, node.Role, roleStyle, frame.Right);
        if (!string.IsNullOrWhiteSpace(node.Goal))
        {
            col = screen.WriteText(frame.Y, col, $" ({node.Goal})", 0, frame.Right);
        }

        var meta = new List<string>(4);
        if (!string.IsNullOrWhiteSpace(node.LastActivity)) meta.Add(node.LastActivity);
        if (node.DependsOn is { Count: > 0 } deps) meta.Add($"← [{string.Join(", ", deps)}]");
        if (node.Tokens > 0) meta.Add($"{FormatTokens(node.Tokens)} tokens");
        if (isExpanded || node.ToolUses > 0 || node.Tokens > 0 || !string.IsNullOrWhiteSpace(node.LastActivity))
            meta.Add(isExpanded ? "▾" : "▸");
        if (meta.Count > 0)
        {
            screen.WriteText(frame.Y, col, $" · {string.Join(" · ", meta)}", treeStyle, frame.Right);
        }
    }

    /// <summary>渲染蜂群节点展开详情抽屉（2 行缩进：完整目标/依赖 + 最近活动/令牌统计）。</summary>
    public static void RenderSwarmNodeDetail(Screen screen, Rect frame, Theme theme, SwarmNodeSnapshot node)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var indent = new string(' ', (Math.Max(0, node.Depth) + 1) * 2 + 2);
        var deps = node.DependsOn is { Count: > 0 } d ? $" · 依赖: {string.Join(", ", d)}" : string.Empty;
        var stateText = LocalizeSwarmState(node.State);
        screen.WriteText(frame.Y, frame.X, $"{indent}目标: {node.Goal} · 状态: {stateText}{deps}", dim, frame.Right);
        var activity = string.IsNullOrWhiteSpace(node.LastActivity) ? "暂无活动" : node.LastActivity;
        screen.WriteText(frame.Y + 1, frame.X, $"{indent}活动: {activity} · 工具调用 {node.ToolUses} 次 · {FormatTokens(node.Tokens)} tokens", dim, frame.Right);
    }

    private static string LocalizeSwarmState(string state) => state.ToLowerInvariant() switch
    {
        "running" or "in_progress" => "运行中",
        "completed" or "done" => "已完成",
        "waiting_permission" or "waiting" => "等待确认",
        "pending" or "queued" => "待执行",
        "failed" or "error" => "失败",
        "cancelled" or "canceled" => "已取消",
        _ => state,
    };

    /// <summary>
    /// 渲染子代理状态行（M7-7，基准 AgentProgressLine 首行）：
    /// 树形前缀 "├─ "/"└─ "（组末条目收口）dim + 类型名八色（hideType 时描述提升行首、空描述兜底显示类型）+
    /// " (描述)" + " · N tool uses" + " · M tokens" 统计 dim（零令牌省略 token 段）；
    /// 运行中整行 dim（各段样式叠加 Dim=true）。
    /// </summary>
    public static void RenderSubagentStatusRow(Screen screen, Rect frame, Theme theme, bool isLastOfGroup, SubagentEntry entry, bool isRunning, bool hideType)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var typeStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.SubagentColor(entry.AgentType), Dim = isRunning });
        var bodyStyle = isRunning ? dim : 0;
        screen.WriteText(frame.Y, frame.X, isLastOfGroup ? "└─ " : "├─ ", dim, frame.Right);
        var col = hideType && !string.IsNullOrEmpty(entry.Description)
            ? screen.WriteText(frame.Y, frame.X + 3, entry.Description, bodyStyle, frame.Right)
            : screen.WriteText(frame.Y, frame.X + 3, entry.AgentType, typeStyle, frame.Right);
        if (!hideType && !string.IsNullOrEmpty(entry.Description))
        {
            col = screen.WriteText(frame.Y, col, $" ({entry.Description})", bodyStyle, frame.Right);
        }

        col = screen.WriteText(frame.Y, col, $" · {entry.ToolUseCount} tool uses", dim, frame.Right);
        if (entry.TokenCount > 0)
        {
            screen.WriteText(frame.Y, col, $" · {FormatTokens(entry.TokenCount)} tokens", dim, frame.Right);
        }
    }

    /// <summary>
    /// 渲染子代理活动行（M7-7，基准 AgentProgressLine 次行）：
    /// 树延续前缀 "│  ⎿ "/"   ⎿ "（组末条目空格收口）dim + 活动文本（运行中 dim — 基准整行 dim）。
    /// </summary>
    public static void RenderSubagentActivityRow(Screen screen, Rect frame, Theme theme, bool isLastOfGroup, string text, bool isRunning)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var prefix = isLastOfGroup ? "   ⎿ " : "│  ⎿ ";
        screen.WriteText(frame.Y, frame.X, prefix, dim, frame.Right);
        screen.WriteText(frame.Y, frame.X + prefix.Length, text, isRunning ? dim : 0, frame.Right);
    }

    /// <summary>令牌数格式化 — 0 省略 / &lt;1000 原数 / ≥1000 "N.Nk"（基准 "34.5k tokens" 形态）。</summary>
    internal static string FormatTokens(int tokens) =>
        tokens < 1000 ? tokens.ToString() : $"{tokens / 1000.0:0.#}k";

    /// <summary>
    /// 渲染 Markdown 物理行（M7-4）— 从指定列起逐段写，段样式经 MapMarkdownStyle 映射
    ///（Code → permission 色前景，对齐基准 codespan color('permission')；修饰开关直转 TextStyle）。
    /// </summary>
    public static void RenderMarkdownLine(Screen screen, Rect frame, Theme theme, int startCol, IReadOnlyList<MarkdownSegment> segments)
    {
        var col = frame.X + startCol;
        foreach (var segment in segments)
        {
            var style = screen.Styles.GetOrAdd(MapMarkdownStyle(segment.Style, theme));
            col = screen.WriteText(frame.Y, col, segment.Text, style, frame.Right);
        }
    }

    /// <summary>
    /// Markdown 语义样式 → TextStyle（TASK426 排版层级）：
    /// Code 取 permission 色；Link 取 Suggestion 色 + 下划线 — DSG043 P3 视觉决策：基准 chalk.blue 超链接惯例的 theme 键映射，复用现有键零主题改动；
    /// 标题级别经 <see cref="TuiTypography.Heading"/> 映射（H1 品牌色+粗体+下划线 / H2 Suggestion+粗体 / H3 粗体 / H4+ 粗体+暗淡；
    /// HeadingScale 或 Hierarchy 关闭时 helper 原样返回，回退旧 h1/h2 修饰与默认前景）；Bold/Italic 经
    /// <see cref="TuiTypography.Strong"/>/<see cref="TuiTypography.Italic"/> 受控叠加，Dim/Strikethrough 保持既有直转；
    /// 表头 TableHeader 位经 BoldEmphasis 受控加粗；CodeBlock 正文保持旧纯文本基调（语法高亮前景由覆写层保留）。
    /// </summary>
    internal static TextStyle MapMarkdownStyle(MarkdownStyle style, Theme theme)
    {
        var isTableHeader = style.HasFlag(MarkdownStyle.TableHeader);
        var result = new TextStyle
        {
            // 表头候选粗体经 Strong helper 受控施加（BoldEmphasis 关闭时回落纯文本），其余 Bold 位直转保留。
            Bold = style.HasFlag(MarkdownStyle.Bold) && !isTableHeader,
            Italic = style.HasFlag(MarkdownStyle.Italic),
            Underline = style.HasFlag(MarkdownStyle.Underline) || style.HasFlag(MarkdownStyle.Link),
            Dim = style.HasFlag(MarkdownStyle.Dim),
            Strikethrough = style.HasFlag(MarkdownStyle.Strikethrough),
            Foreground = style.HasFlag(MarkdownStyle.Code)
                ? theme.Permission
                : style.HasFlag(MarkdownStyle.Link) ? theme.Suggestion : default,
        };

        var headingLevel = TuiTypography.HeadingLevelOf(style);
        if (headingLevel > 0)
        {
            return TuiTypography.Heading(result, headingLevel, theme);
        }

        if (style.HasFlag(MarkdownStyle.Bold))
        {
            result = TuiTypography.Strong(result);
        }

        if (style.HasFlag(MarkdownStyle.Italic))
        {
            result = TuiTypography.Italic(result);
        }

        // 表头强调：BoldEmphasis 开关受控（helper 关闭时不额外叠加；基础 Bold 位由布局层保留）。
        if (isTableHeader)
        {
            result = TuiTypography.Strong(result);
        }

        return result;
    }

    /// <summary>
    /// 代码行高亮覆写（M7-5）— 段文本已写完后按 token 色段覆写前景（保留 rune 与宽度标记，
    /// 只换 StyleId；色段坐标系 = 行段文本，调用方补 startCol 偏移；同色相邻段由 StylePool intern 合并）。
    /// </summary>
    public static void ApplyCodeHighlight(Screen screen, int row, int startCol, IReadOnlyList<HighlightSpan> spans, int rightBound = int.MaxValue, Color? background = null)
    {
        var bound = Math.Min(rightBound, screen.Cols);
        if (background is { } bg)
        {
            var bgStyle = screen.Styles.GetOrAdd(new TextStyle { Background = bg });
            for (var col = Math.Max(0, startCol); col < bound; col++)
            {
                var cell = screen[row, col];
                screen[row, col] = cell with { StyleId = bgStyle };
            }
        }

        foreach (var span in spans)
        {
            var styleId = screen.Styles.GetOrAdd(new TextStyle { Foreground = Color.FromRgb(span.R, span.G, span.B), Background = background ?? default });
            for (var offset = 0; offset < span.Length; offset++)
            {
                var col = startCol + span.Start + offset;
                if (col < 0 || col >= bound)
                {
                    continue;
                }

                var cell = screen[row, col];
                screen[row, col] = cell with { StyleId = styleId };
            }
        }
    }
}
