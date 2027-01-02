namespace NativeTui.Core.Repl;

public static partial class MessageRenderer
{
    /// <summary>
    /// 渲染工具调用消息：● + 空格 + bold 工具名 + 默认样式 (参数摘要)，名字与摘要间无间隔。
    /// 参数含换行时多行显示（Bash 多行命令 — 基准 Ink wrap 语义）：首行 "(" + 首段不闭合，
    /// 续行缩进对齐参数列（工具名后括号列），末行尾闭合括号（基准 AssistantToolUseMessage 括号包全文）。
    /// TASK069-M2 — ● 状态口径对齐基准 ToolUseLoader：未决默认前景 + dim + 600ms 方波闪烁；
    /// 完成 success 色恒亮；错误 error 色恒亮（此前恒 theme.Text，工具成败不可见）。
    /// </summary>
    public static void RenderToolCall(Screen screen, Rect frame, Theme theme, string toolName, string args,
        bool isActive = false, bool hasError = false, long animTimeMs = 0)
    {
        var bullet = screen.Styles.GetOrAdd(BulletStyle(theme, isActive, hasError));
        // TASK426 排版层级：工具名 Strong 加粗，括号/参数 Secondary 暗淡；开关关闭时 helper 回退旧样式。
        var bold = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle()));
        var argsStyle = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle()));
        var bulletChar = BulletChar(isActive, hasError, animTimeMs);
        // TASK418 P-16 — 图标仅替换形状，颜色仍走 BulletStyle；闪烁暗相位恒空格，布局不跳动。
        var prefix = bulletChar == " " ? " " : ToolBulletIcon(toolName);
        screen.WriteText(frame.Y, frame.X, $"{prefix} ", bullet, frame.Right);
        var col = screen.WriteText(frame.Y, frame.X + 2, toolName, bold, frame.Right);
        var lines = ExpandTabs(args).Split('\n');
        var firstSegment = lines[0].TrimEnd('\r');
        screen.WriteText(frame.Y, col, lines.Length == 1 ? $"({firstSegment})" : $"({firstSegment}", argsStyle, frame.Right);
        for (var i = 1; i < lines.Length; i++)
        {
            var text = lines[i].TrimEnd('\r');
            var isLast = i == lines.Length - 1;
            screen.WriteText(frame.Y + i, col, isLast ? $"{text})" : text, argsStyle, frame.Right);
        }
    }

    /// <summary>● 动画口径（基准 ToolUseLoader：`t1 = isError || !isUnresolved || isBlinking ? ● : " "`）—
    /// 未决且动画中按 600ms 方波在 ●/空格间切换；完成/错误恒亮（布局不跳动，文案恒 X+2 起）。
    /// TASK427 — reduced motion 时闪烁相位恒亮（圆点不熄灭）。单一实现源 — 工具行 / 聚合摘要行 / 子代理组头共用。</summary>
    internal static string BulletChar(bool isActive, bool hasError, long animTimeMs)
    {
        var BlinkIntervalMs = TuiParams.GetInt("MessageRenderer.ToolBlinkIntervalMs"); // yaml默认 600
        return hasError || !isActive || TuiMotion.BlinkOn(animTimeMs, BlinkIntervalMs) ? Figures.MessageBullet : " ";
    }

    /// <summary>● 颜色口径（基准 `color = isUnresolved ? undefined : isError ? error : success`）：
    /// 未决 → 默认前景 + dim；完成 → success；错误 → error。单一实现源（同 <see cref="BulletChar"/>）。</summary>
    internal static TextStyle BulletStyle(Theme theme, bool isActive, bool hasError) => isActive
        ? new TextStyle { Dim = true }
        : new TextStyle { Foreground = hasError ? theme.Error : theme.Success };

    /// <summary>
    /// TASK418 P-16 — 工具调用行前缀图标（开关 <c>MessageRenderer.ToolIcons</c>，默认 0 = 现状圆点）。
    /// 映射按工具名归一（小写 + 去下划线/连字符，与主参数映射表同口径）；
    /// 未命中（含 <c>mcp__&lt;server&gt;__&lt;tool&gt;</c> 形态）回退 <see cref="Figures.MessageBullet"/>。
    /// 图标恒 1 列宽（无 emoji），前缀总宽 2 列（图标 + 空格），与现状 `● ` 列位一致。
    /// </summary>
    /// <param name="toolName">显示工具名（Edit 派生 Create/Update 亦归入编辑类）。</param>
    /// <returns>前缀符号；开关关或未命中时返回现状圆点。</returns>
    private static string ToolBulletIcon(string toolName)
    {
        if (TuiParams.GetInt("MessageRenderer.ToolIcons") == 0)
        {
            return Figures.MessageBullet;
        }

        var normalized = toolName.Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
        return normalized switch
        {
            "read" => "▤",
            "grep" or "glob" => "◎",
            "edit" or "write" or "notebookedit" or "create" or "update" => "✎",
            "bash" or "tmux" => "$",
            "webfetch" or "websearch" => "↗",
            "agent" => "⑂",
            "task" => "✓",
            _ => Figures.MessageBullet,
        };
    }

    /// <summary>渲染工具结果消息："  ⎿  " 前缀整体 dim（单一 Text span），正文默认样式。</summary>
    public static void RenderToolResult(Screen screen, Rect frame, Theme theme, string text)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, Figures.ToolResultIndent, dim, frame.Right);
        screen.WriteText(frame.Y, frame.X + Figures.ToolResultIndent.Length, text, 0, frame.Right);
    }

    /// <summary>
    /// 渲染工具结果摘要的一行（首行带 "  ⎿  " dim 前缀，续行用等宽空格缩进对齐正文列）：
    /// 此前摘要恒单行 + <c>frame.Right</c> 硬裁，宿主本地命令反馈（/theme 未知名、/export 参数错）
    /// 的尾句「（大小写敏感，如 /theme dark）」在 120 列里只剩「（大小写敏感，如 /t」—— 可操作建议被裁掉。
    /// </summary>
    public static void RenderToolResultLine(Screen screen, Rect frame, Theme theme, string text, bool isFirst)
    {
        if (!isFirst)
        {
            var indent = new string(' ', Figures.ToolResultIndent.Length);
            screen.WriteText(frame.Y, frame.X, indent, 0, frame.Right);
            screen.WriteText(frame.Y, frame.X + indent.Length, text, 0, frame.Right);
            return;
        }

        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, Figures.ToolResultIndent, dim, frame.Right);
        screen.WriteText(frame.Y, frame.X + Figures.ToolResultIndent.Length, text, 0, frame.Right);
    }

    /// <summary>摘要按帧宽折行（正文列宽 = 帧宽 - "  ⎿  " 前缀宽）— 与 <see cref="RenderToolResultLine"/> 同行数。</summary>
    internal static string[] WrapToolResultLines(string text, int width) =>
        PermissionTextWrap.Wrap(ExpandTabs(text), Math.Max(1, width - Figures.ToolResultIndent.Length));

    /// <summary>渲染工具结果首行「展开态」— 满行展开块背景 + dim 前缀 + 正文（ctrl+o 展开后调用）。</summary>
    public static void RenderExpandedToolResult(Screen screen, Rect frame, Theme theme, string text)
    {
        var body = ExpandedBlockFill(screen, frame, theme);
        var prefix = screen.Styles.GetOrAdd(new TextStyle { Dim = true, Background = theme.ExpandedBlockBackground });
        screen.WriteText(frame.Y, frame.X, Figures.ToolResultIndent, prefix, frame.Right);
        screen.WriteText(frame.Y, frame.X + Figures.ToolResultIndent.Length, text, body, frame.Right);
    }

    /// <summary>
    /// 渲染工具错误结果块的一行（TASK069-M5 — 对齐基准 FallbackToolUseErrorMessage）：
    /// 首行 "  ⎿  " 前缀 dim + 正文 error 色；续行按 ToolResultIndent 等宽空格缩进 + error 色
    ///（基准 MessageResponse 前缀列固定，错误 Text color="error" 承载全文）。
    /// </summary>
    public static void RenderToolErrorLine(Screen screen, Rect frame, Theme theme, string text, bool isFirst)
    {
        var error = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Error });
        var errorText = ExpandTabs(text);
        if (!isFirst)
        {
            var indent = new string(' ', Figures.ToolResultIndent.Length);
            screen.WriteText(frame.Y, frame.X, indent, 0, frame.Right);
            screen.WriteText(frame.Y, frame.X + indent.Length, errorText, error, frame.Right);
            return;
        }

        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, Figures.ToolResultIndent, dim, frame.Right);
        screen.WriteText(frame.Y, frame.X + Figures.ToolResultIndent.Length, errorText, error, frame.Right);
    }

    /// <summary>渲染错误块折叠提示（缩进同续行 + dim — 基准 `… +N lines (ctrl+o to see all)`）。</summary>
    public static void RenderErrorCollapseHint(Screen screen, Rect frame, Theme theme, int hiddenLines)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var indent = new string(' ', Figures.ToolResultIndent.Length);
        screen.WriteText(frame.Y, frame.X, indent, 0, frame.Right);
        screen.WriteText(frame.Y, frame.X + indent.Length, ToolFoldingPolicy.ErrorHiddenLinesHint(hiddenLines), dim, frame.Right);
    }

    /// <summary>
    /// 渲染 diff 统计头（TASK069-M3 — 对齐基准 FileEditToolUpdatedMessage）：
    /// "  ⎿  " dim 前缀 + `Added N lines, removed M lines`（数字 bold，单侧变更省略另一侧）。
    /// </summary>
    public static void RenderDiffStats(Screen screen, Rect frame, Theme theme, DiffStats stats)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, Figures.ToolResultIndent, dim, frame.Right);
        var bold = screen.Styles.GetOrAdd(new TextStyle { Bold = true });
        var col = frame.X + Figures.ToolResultIndent.Length;
        foreach (var (text, isBold) in stats.Segments())
        {
            col = screen.WriteText(frame.Y, col, text, isBold ? bold : 0, frame.Right);
        }
    }

    /// <summary>渲染思考摘要行（结构化消息）：∴ 前缀 + "思考"（收起态带 " · ctrl+o 展开推理" /
    /// 展开态 " ▾"），整行 dim。时长不在此行显示 — 归 spinner 行 "thought for Ns"（对齐基准
    /// SpinnerAnimationRow thinkingStatus 口径；durationMs 参数仅为既有调用方兼容保留，
    /// 渲染不消费）。</summary>
    public static void RenderThinkingSummary(Screen screen, Rect frame, Theme theme, int durationMs, bool expanded)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var suffix = expanded ? " ▾" : " · ctrl+o 展开推理";
        screen.WriteText(frame.Y, frame.X, $"{Figures.ThereforeSign} 思考{suffix}", dim, frame.Right);
    }

    /// <summary>渲染思考内容行（展开态 CoT 全文）：⎿ + 2 空格缩进，dim 基调 Markdown 行内渲染
    ///（TASK064/TASK065 P3）— 行内语法经 InlineMarkdownParser 轻量解析（**bold**/*italic*/`code` 三件套），
    /// 段样式叠 Dim 基调（基准思考块 = dim Markdown）；无行内语法行/列表/引用/标题等块级行 = 纯文本 dim
    ///（现行为完整保留）；截断守卫在消息项 TruncateThinking — 行数按 \n 计与段渲染无关。</summary>
    public static void RenderThinkingContent(Screen screen, Rect frame, Theme theme, string content)
    {
        // TASK426 排版层级：思考正文走 Hint（Secondary dim + Italic 斜体，分别受 DimSecondary/ItalicAccent 开关控制）；
        // Hierarchy=0 时 helper 原样回退旧 dim 基调。
        var hint = screen.Styles.GetOrAdd(TuiTypography.Hint(new TextStyle()));
        var indent = $"{Figures.ToolResultIndent}  ";
        var row = frame.Y;
        foreach (var line in ExpandTabs(content).Split('\n')) {
            var text = line.TrimEnd('\r');
            if (text.Length > 0) {
                screen.WriteText(row, frame.X, indent, hint, frame.Right);
                RenderThinkingInline(screen, row, frame.X + indent.Length, frame.Right, theme, text, hint);
            }
            row++;
        }
    }

    /// <summary>渲染 CoT「展开态」内容行 — 满行展开块背景 + dim 基调 Markdown 行内渲染。
    /// 与折叠态 <see cref="RenderThinkingContent"/> 同构，仅底色不同（ctrl+o 展开后调用）。</summary>
    public static void RenderExpandedThinkingContent(Screen screen, Rect frame, Theme theme, string content)
    {
        ExpandedBlockFill(screen, frame, theme);
        // CoT 基调是 dim：文字样式须同时带 Dim + 展开块背景（折叠态同 dim 语义，仅底色不同）；
        // TASK426 排版层级：同走 Hint（dim + Italic，开关受控），背景保持现有展开块对比。
        var hintWithBg = screen.Styles.GetOrAdd(TuiTypography.Hint(
            new TextStyle { Background = theme.ExpandedBlockBackground }));
        var indent = $"{Figures.ToolResultIndent}  ";
        var row = frame.Y;
        foreach (var line in ExpandTabs(content).Split('\n'))
        {
            // 每行都要铺底：frame 高度为内容行数，ExpandedBlockFill 只铺 frame.Y 单行。
            if (row > frame.Y)
            {
                ExpandedBlockFill(screen, frame with { Y = row }, theme);
            }
            var text = line.TrimEnd('\r');
            if (text.Length > 0)
            {
                screen.WriteText(row, frame.X, indent, hintWithBg, frame.Right);
                RenderThinkingInline(screen, row, frame.X + indent.Length, frame.Right, theme, text, hintWithBg,
                    theme.ExpandedBlockBackground);
            }
            row++;
        }
    }

    /// <summary>渲染工具错误「展开态」行 — 满行展开块背景 + error 前景（ctrl+o 展开后调用）。</summary>
    public static void RenderExpandedToolErrorLine(Screen screen, Rect frame, Theme theme, string text, bool isFirst)
    {
        var body = ExpandedBlockFill(screen, frame, theme);
        var prefix = screen.Styles.GetOrAdd(new TextStyle { Dim = true, Background = theme.ExpandedBlockBackground });
        var errorStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Error, Background = theme.ExpandedBlockBackground });
        var errorText = ExpandTabs(text);
        var indent = new string(' ', Figures.ToolResultIndent.Length);
        if (!isFirst)
        {
            // 续行缩进与折叠态一致（ToolResultIndent 5 列），仅底色不同
            screen.WriteText(frame.Y, frame.X, indent, body, frame.Right);
            screen.WriteText(frame.Y, frame.X + indent.Length, errorText, errorStyle, frame.Right);
            return;
        }
        screen.WriteText(frame.Y, frame.X, Figures.ToolResultIndent, prefix, frame.Right);
        screen.WriteText(frame.Y, frame.X + indent.Length, errorText, errorStyle, frame.Right);
    }

    /// <summary>CoT 行内段渲染 — 有行内语法走段写（样式经 MapMarkdownStyle 映射后叠 Dim 基调：
    /// bold/italic 保持 dim、code permission 前景 + dim）；无语法纯文本 dim 单写（降级现行为）。</summary>
    private static void RenderThinkingInline(Screen screen, int row, int col, int right, Theme theme, string text, int dimStyleId)
    {
        RenderThinkingInline(screen, row, col, right, theme, text, dimStyleId, null);
    }

    /// <summary>CoT 行内段渲染（展开态重载）— 段样式额外叠展开块背景，避免覆写铺好的底色。</summary>
    private static void RenderThinkingInline(Screen screen, int row, int col, int right, Theme theme, string text,
        int dimStyleId, Color? expandedBackground)
    {
        var segments = InlineMarkdownParser.ParseLine(text);
        if (segments.Count == 0)
        {
            screen.WriteText(row, col, text, dimStyleId, right);
            return;
        }

        foreach (var segment in segments)
        {
            // TASK426 排版层级：行内语法样式保留（bold/italic/code 前景不破），dim 基调经 Secondary 开关受控叠加。
            var segmentStyle = TuiTypography.Secondary(MapMarkdownStyle(segment.Style, theme));
            if (expandedBackground is { } bg)
            {
                segmentStyle = segmentStyle with { Background = bg };
            }
            var style = screen.Styles.GetOrAdd(segmentStyle);
            col = screen.WriteText(row, col, segment.Text, style, right);
        }
    }

    /// <summary>渲染错误消息：● + 空格 + 正文，全部 theme.Error 红色（bridge error 事件）。</summary>
    public static void RenderError(Screen screen, Rect frame, Theme theme, string text) =>
        RenderErrorLine(screen, frame, theme, text, isFirst: true);

    /// <summary>错误正文起始列 — 首行 "● " 与续行缩进同为 2 列，折行可用宽度 = 内容宽 - 此值。</summary>
    public const int ErrorBodyIndent = 2;

    /// <summary>
    /// 渲染错误消息的一行（TASK069-E4）：首行 "● " + error 色正文；续行 <see cref="ErrorBodyIndent"/> 列缩进（对齐 ● 后正文列）。
    /// </summary>
    public static void RenderErrorLine(Screen screen, Rect frame, Theme theme, string text, bool isFirst)
    {
        // TASK426 排版层级：错误图标 ● 经 Strong 加粗并保持 Error 前景；错误正文保持 Error 主对比（不压暗）。
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Error });
        var icon = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = theme.Error }));
        var errorText = ExpandTabs(text);
        if (!isFirst)
        {
            screen.WriteText(frame.Y, frame.X, "  ", 0, frame.Right);
            screen.WriteText(frame.Y, frame.X + ErrorBodyIndent, errorText, body, frame.Right);
            return;
        }

        screen.WriteText(frame.Y, frame.X, $"{Figures.MessageBullet} ", icon, frame.Right);
        screen.WriteText(frame.Y, frame.X + ErrorBodyIndent, errorText, body, frame.Right);
    }

    /// <summary>渲染错误正文截断的展开引导（dim，2 列缩进 — 基准 CtrlOToExpand）。</summary>
    public static void RenderErrorExpandHint(Screen screen, Rect frame, Theme theme)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X + 2, ToolFoldingPolicy.ErrorExpandHint, dim, frame.Right);
    }

    /// <summary>渲染 diff hunk 头："    @@ … @@"（4 空格缩进，整行 dim 弱化）。</summary>
    public static void RenderDiffHeader(Screen screen, Rect frame, Theme theme, string header)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, $"    {header}", dim, frame.Right);
    }

    /// <summary>
    /// 渲染单个 diff 行（TASK066 板块 F 基建 F1 — 行号 gutter + 语法高亮增强）：
    /// 布局 = 4 空格缩进 + 行号 gutter（' ' + 右对齐 digits 位 + ' '，基准 color-diff addLineNumber
    /// L726-745 同形态）+ marker（+/-/空格）+ 正文；行号 null 但 digits&gt;0 时空占位（wrap 续行对齐语义）；
    /// digits=0（畸形 hunk 头全 patch 无行号）降级旧无 gutter 形态。
    /// 着色：added/removed 行整行背景 DiffAdded/DiffRemoved 满宽填充（基准 wrapText L713-723 pad 到行尾 —
    /// solid 红绿条）+ gutter/marker 前景 DiffAddedWord/DiffRemovedWord（decoration 语义，基准
    /// decorationColor）；context 行整行 dim 无背景（现形态保留）。
    /// 语法叠加：spans 非 null 时正文按段切写 — 段前景 = token RGB、背景保持行底色（基准 applyBackground
    /// L768-817 只换背景保前景的 w2 镜像：前景域语法色 + 背景域 diff 色正交叠加）；Removed 行恒无 spans
    ///（调用侧不提供 — 基准 marker==='-' 不高亮）；spans 坐标 = Content 的 UTF-16 字符区间，分段写由
    /// WriteText 返回列推进对齐宽字符。
    /// </summary>
    /// <param name="line">diff 行（Kind 决定 marker 与配色）。</param>
    /// <param name="lineNumber">单列行号（null = 该行无行号 — gutter 空占位）。</param>
    /// <param name="gutterDigits">gutter 行号位数（0 = 整块降级无 gutter 列）。</param>
    /// <param name="syntaxSpans">该行 token 色段（null/空 = 无语法高亮纯 diff 色正文）。</param>
    public static void RenderDiffLine(Screen screen, Rect frame, Theme theme, DiffLine line, int? lineNumber, int gutterDigits, IReadOnlyList<HighlightSpan>? syntaxSpans)
    {
        var marker = line.Kind switch
        {
            DiffLineKind.Added => "+",
            DiffLineKind.Removed => "-",
            _ => " ",
        };
        var gutter = GutterText(lineNumber, gutterDigits);
        var content = ExpandTabs(line.Content);

        if (line.Kind is DiffLineKind.Added or DiffLineKind.Removed)
        {
            RenderChangedDiffLine(screen, frame, theme, line, marker, gutter, content, syntaxSpans);
            return;
        }

        // context 行：4 缩进 + gutter + 空格 marker + dim 正文（现形态 + gutter 列；基准 context 无背景 dimColor）
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, $"    {gutter}{marker}{content}", dim, frame.Right);
    }

    /// <summary>制表符展开 4 空格（对齐 PastedContentTracker.ExpandTabs 既有口径）。
    /// 必要性：WriteText 把 '\t' 当零宽跳过，工具输出/补丁里的制表缩进会被整段吞掉 —
    /// 真机取证表现为行号与正文粘连（`1public class Demo {`）。</summary>
    internal static string ExpandTabs(string text) =>
        text.IndexOf('\t') < 0 ? text : text.Replace("\t", "    ", StringComparison.Ordinal);

    /// <summary>gutter 列文本 — 有行号 ' ' + 右对齐 digits 位 + ' '；无行号但 digits&gt;0 空占位
    ///（基准 wrap 续行 ' '.repeat(maxDigits+2) 对齐语义）；digits=0 空串（降级无 gutter）。
    /// internal — transcript 纯文本投影（TASK108 P16）复用同一列格式，避免第二套对齐算法。</summary>
    internal static string GutterText(int? lineNumber, int gutterDigits) =>
        gutterDigits <= 0
            ? string.Empty
            : lineNumber is { } number
                ? $" {number.ToString().PadLeft(gutterDigits)} "
                : new string(' ', gutterDigits + 2);

    /// <summary>added/removed 行渲染 — 满行背景 + gutter/marker decoration 前景 + 正文语法段切写。</summary>
    private static void RenderChangedDiffLine(Screen screen, Rect frame, Theme theme, DiffLine line, string marker, string gutter,
        string content, IReadOnlyList<HighlightSpan>? syntaxSpans)
    {
        // TASK418 P-17 — 开关 MessageRenderer.DiffDimmedBackground（默认 0）：变更行改用 *Dimmed 弱化档底色；
        // 前景（gutter/marker decoration、正文/语法 token）与背景正交叠加，不被底色覆盖。
        var dimmedBackground = TuiParams.GetInt("MessageRenderer.DiffDimmedBackground") != 0;
        var background = line.Kind == DiffLineKind.Added
            ? (dimmedBackground ? theme.DiffAddedDimmed : theme.DiffAdded)
            : (dimmedBackground ? theme.DiffRemovedDimmed : theme.DiffRemoved);
        var decoration = line.Kind == DiffLineKind.Added ? theme.DiffAddedWord : theme.DiffRemovedWord;

        // 满行背景填充（基准 solid 红绿条 — 语法前景与 diff 背景正交叠加的底板）
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = background });
        screen.WriteText(frame.Y, frame.X, new string(' ', frame.Width), fill, frame.Right);

        // gutter + marker（decoration 前景 + 行背景 — 基准 addLineNumber/addMarker 样式合成）
        var gutterStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = decoration, Background = background });
        var col = screen.WriteText(frame.Y, frame.X, $"    {gutter}{marker}", gutterStyle, frame.Right);

        // 正文：无语法段 = 默认前景 + 行背景（基准 defaultStyle fg=theme.foreground）；
        // 有语法段 = 段内 token RGB 前景 + 行背景，段间隙默认前景（背景恒保持 — applyBackground 语义）。
        // 含语法段时用未展开原文（spans 坐标基于原文 UTF-16 偏移，展开会错位）。
        var bodyStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Text, Background = background });
        if (syntaxSpans is null || syntaxSpans.Count == 0)
        {
            screen.WriteText(frame.Y, col, content, bodyStyle, frame.Right);
            return;
        }

        var raw = line.Content.AsSpan();
        var prevEnd = 0;
        foreach (var span in syntaxSpans)
        {
            var start = Math.Clamp(span.Start, 0, content.Length);
            var end = Math.Clamp(span.Start + span.Length, start, raw.Length);
            if (end <= start)
            {
                continue;
            }

            if (start > prevEnd)
            {
                col = screen.WriteText(frame.Y, col, raw[prevEnd..start], bodyStyle, frame.Right);
            }

            var syntaxStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = Color.FromRgb(span.R, span.G, span.B), Background = background });
            col = screen.WriteText(frame.Y, col, raw[start..end], syntaxStyle, frame.Right);
            prevEnd = end;
        }

        if (prevEnd < raw.Length)
        {
            screen.WriteText(frame.Y, col, raw[prevEnd..], bodyStyle, frame.Right);
        }
    }

    /// <summary>渲染折叠提示："    … +N lines (Ctrl+O)"（dim；Ctrl+O 切换 DiffResultItem.IsExpanded — M8-4 展开后此行消失）。</summary>
    public static void RenderDiffCollapseHint(Screen screen, Rect frame, Theme theme, int hiddenLines)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, $"    … +{hiddenLines} lines (Ctrl+O)", dim, frame.Right);
    }

    /// <summary>
    /// 渲染工具输出续行（折叠首行之后的后续行）— ToolResultIndent 等宽空格缩进（5 列）+ 行内容默认样式
    ///（基准 MessageResponse row 布局：⎿ 前缀列固定，续行在右列 wrap 对齐；行尾 \r 去除 — 模型输出统一 \n）。
    /// <para>TASK181 D5 — <paramref name="dim"/> 弱化引擎注入行（`&lt;system-reminder&gt;…` 那段），
    /// 让"这不是文件内容"在消息流里一眼可辨。</para>
    /// </summary>
    public static void RenderToolOutputLine(Screen screen, Rect frame, Theme theme, string line, bool dim = false)
    {
        var indent = new string(' ', Figures.ToolResultIndent.Length);
        var style = dim ? screen.Styles.GetOrAdd(new TextStyle { Dim = true }) : 0;
        screen.WriteText(frame.Y, frame.X, $"{indent}{ExpandTabs(line).TrimEnd('\r')}", style, frame.Right);
    }

    /// <summary>输出块里的引擎注入标记行（TASK181 D5 — 与详情页同一句文案，dim + 缩进）。</summary>
    public static void RenderEngineInjectionMarker(Screen screen, Rect frame, Theme theme, int lineCount)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, $"{Figures.ToolResultIndent}{EngineInjection.MarkerText(lineCount)}",
            dim, frame.Right);
    }

    /// <summary>展开块背景填充 — 与 RenderUser 满行灰底同构（先铺底、后写带背景样式的文字）。
    /// 供工具输出 / CoT / 错误正文的 ctrl+o 展开态共用，使展开内容在消息流里一眼可辨。</summary>
    internal static int ExpandedBlockFill(Screen screen, Rect frame, Theme theme)
    {
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = theme.ExpandedBlockBackground });
        for (var col = frame.X; col < frame.Right; col++)
        {
            screen[frame.Y, col] = new Cell(new Rune(' '), fill, CellWidth.Default);
        }
        return screen.Styles.GetOrAdd(new TextStyle { Background = theme.ExpandedBlockBackground });
    }

    /// <summary>渲染工具输出「展开态」行 — 满行展开块背景 + 等宽缩进正文（ctrl+o 展开后调用，
    /// 与折叠态 <see cref="RenderToolOutputLine"/> 的零背景形成视觉区分）。
    /// <para>TASK181 D5 — <paramref name="dim"/> 时保留块底色、只压暗文字（注入行仍然属于该工具结果，
    /// 不能把卡片底色挖出洞来）。</para></summary>
    public static void RenderExpandedToolOutputLine(Screen screen, Rect frame, Theme theme, string line, bool dim = false)
    {
        var body = ExpandedBlockFill(screen, frame, theme);
        var indent = new string(' ', Figures.ToolResultIndent.Length);
        var style = dim
            ? screen.Styles.GetOrAdd(new TextStyle { Background = theme.ExpandedBlockBackground, Dim = true })
            : body;
        screen.WriteText(frame.Y, frame.X, $"{indent}{ExpandTabs(line).TrimEnd('\r')}", style, frame.Right);
    }

    /// <summary>
    /// 渲染工具输出折叠提示行 — ToolResultIndent 等宽缩进 + "… +N lines (ctrl+o)" 整行 dim
    ///（基准 terminal.ts renderTruncatedContent L107 ctrlOToExpand 展开引导）。
    /// </summary>
    public static void RenderToolOutputHint(Screen screen, Rect frame, Theme theme, int hiddenLines)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var indent = new string(' ', Figures.ToolResultIndent.Length);
        screen.WriteText(frame.Y, frame.X, $"{indent}{ToolFoldingPolicy.HiddenLinesHint(hiddenLines)}", dim, frame.Right);
    }

    /// <summary>渲染无输出占位行 — "  ⎿  (No output)" 整行 dim（BashToolResultMessage.tsx L156 stdout/stderr 皆空）。</summary>
    public static void RenderNoOutput(Screen screen, Rect frame, Theme theme)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, $"{Figures.ToolResultIndent}{ToolFoldingPolicy.NoOutputText}", dim, frame.Right);
    }

    /// <summary>
    /// 渲染工具分组聚合摘要行（CollapsedReadSearchContent.tsx L448-461 汉化形态）：
    /// ● + 摘要文案 + 活动态 "…" + dim " (ctrl+o)"（活动态 ● 600ms 方波闪烁 — 基准 ToolUseLoader+useBlink，
    /// 与 RenderSubagentHeader 同相位口径）；完成态整行 dim（基准 dimColor={!isActiveGroup}）。
    /// </summary>
    public static void RenderCollapsedGroupSummary(Screen screen, Rect frame, Theme theme, string text, bool isActive, long animTimeMs)
    {
        var BlinkIntervalMs = TuiParams.GetInt("MessageRenderer.ToolBlinkIntervalMs"); // yaml默认 600
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        // TASK427 — reduced motion 时摘要圆点不闪（恒显 ●）；完成态原语义不变。
        var bullet = !isActive || TuiMotion.BlinkOn(animTimeMs, BlinkIntervalMs) ? Figures.MessageBullet : " ";
        screen.WriteText(frame.Y, frame.X, $"{bullet} ", dim, frame.Right);
        if (isActive)
        {
            var col = screen.WriteText(frame.Y, frame.X + 2, $"{text}…", 0, frame.Right);
            screen.WriteText(frame.Y, col, " (ctrl+o)", dim, frame.Right);
        }
        else
        {
            screen.WriteText(frame.Y, frame.X + 2, text, dim, frame.Right);
        }
    }

    /// <summary>
    /// 渲染小终端塌缩进度单行（AgentTool/UI.tsx L495-502 condensed 形态）：
    /// "  ⎿  In progress… · N tool use(s)" — 前缀与文案 dim、计数 bold（单数 tool use / 复数 tool uses）。
    /// </summary>
    public static void RenderCondensedToolProgress(Screen screen, Rect frame, Theme theme, int toolUses)
    {
        // TASK426 排版层级：前缀/文案 Secondary dim、计数 Strong 加粗，均经 helper 开关受控；默认态与旧 Dim/Bold 一致。
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle()));
        var bold = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle()));
        screen.WriteText(frame.Y, frame.X, Figures.ToolResultIndent, dim, frame.Right);
        var col = screen.WriteText(frame.Y, frame.X + Figures.ToolResultIndent.Length, "In progress… · ", dim, frame.Right);
        col = screen.WriteText(frame.Y, col, toolUses.ToString(), bold, frame.Right);
        screen.WriteText(frame.Y, col, toolUses == 1 ? " tool use" : " tool uses", dim, frame.Right);    }

}
