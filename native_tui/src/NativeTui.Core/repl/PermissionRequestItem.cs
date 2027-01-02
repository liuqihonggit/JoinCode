namespace NativeTui.Core.Repl;

/// <summary>
/// 权限对话框消息项（M7-3 + S8 per-tool 形态）— 对齐基准 FallbackPermissionRequest 渲染结构
///（PermissionDialog 顶边框 + PermissionRequestTitle 标题 + 工具/描述行 + PermissionPrompt 问题与选项 + Esc 提示）：
/// margin 1 + 顶边框（permission 色全宽，仅 top 无角）+ 标题（1 缩进 bold permission）
/// + paddingY 空行 + 工具行（3 缩进 bold 名 + (描述)）+ 描述行（3 缩进 dim，空描述折叠）
/// + S8 形态区（Bash：命令全文折行 dim + 危险警告 warning 色 / File：路径 + patch 摘要 +N/-M；
///   路径已出现在描述行时省略独立路径行，避免同一路径上下相邻重复 — TASK221）
/// + paddingY 空行 + 问题行（"Do you want to proceed?"）+ 三档数字前缀选项（焦点 ❯ suggestion）
/// + Esc 提示 margin + "Esc to cancel" dim（Bash 形态附 ctrl+e 展开详情提示）。
/// 状态源 = PermissionCoordinator（焦点/请求），Begin 时插入 Messages，Complete 时移除；
/// 形态数据 = ToolPermissionForms.Derive（Fallback 时渲染零行为变化 — 既有测试零破坏锚点）。
/// </summary>
public sealed class PermissionRequestItem(PermissionCoordinator coordinator) : IScrollItem, IAnimatable
{
    /// <summary>三档选项标签（对齐基准 yes / yes-dont-ask-again / no；dont-ask 文案合并 toolName 语境简化为固定串）。</summary>
    private static readonly string[] OptionLabels =
    [
        "允许",
        "允许，此工具不再询问",
        "拒绝",
    ];

    /// <summary>协调器（焦点与请求状态的唯一来源）。</summary>
    public PermissionCoordinator Coordinator { get; } = coordinator;

    /// <summary>内容高度 = Fallback 骨架 12（margin1+边框1+标题1+空1+工具1+空1+问题1+选项3+Esc空1+Esc1）
    /// + 描述(空则 0；折行开关开时按折行数) + 形态区行数（Bash：命令折行 + 警告 0/1 / File：独立路径 0/1 + patch 0/1）
    /// + 反馈输入行（P3 — Tab 展开时 1 行）+ 触发原因区（P5 — 规则内容非空时 2 行）
    /// + 解释区行数（P4）+ 选项折行超额行数 + Esc 提示折行超额行数（TASK423 — 骨架 12 已含首行 Esc；折行开关关时超额 0）。</summary>
    public int MeasureHeight(int width) =>
        12 + DescriptionLines(width).Length + FormRows(width) + FeedbackRows + ReasonRows + ExplanationRows(width)
            + OptionExtraRows(width) + EscHintRows(width);

    /// <summary>解释区行数（P4 — 未展开 0；加载/不可用各「空行 + 1 行」；就绪为「空行 + 解释 + 空行 + 为什么 + 空行 + 风险」，
    /// 三段均按显示列宽折行 — 与 Render 用同参数同函数，行数必然一致）。</summary>
    private int ExplanationRows(int width) => Coordinator.ExplanationPhase switch
    {
        PermissionExplanationPhase.Loading => 2,
        PermissionExplanationPhase.Unavailable => 2,
        PermissionExplanationPhase.Ready => 1
            + ExplanationLines(width, Coordinator.Explanation?.Explanation).Length
            + 1
            + ExplanationLines(width, Coordinator.Explanation?.Reasoning).Length
            + 1
            + ExplanationLines(width, RiskLine(Coordinator.Explanation)).Length,
        _ => 0,
    };

    /// <summary>解释文本折行（缩进外的可用列宽 — 与命令区同一折行实现，CJK 按 2 列）。</summary>
    private static string[] ExplanationLines(int width, string? text) =>
        string.IsNullOrEmpty(text)
            ? []
            : PermissionTextWrap.Wrap(text, Math.Max(1, width - ToolPermissionForms.CommandIndent));

    /// <summary>风险行文本 — 「低风险: 一句话」（等级标签另外上色）。</summary>
    private static string RiskLine(PermissionExplanationView? view) =>
        view is null ? string.Empty : $"{RiskLabel(view.RiskBand)}: {view.Risk}";

    /// <summary>风险档位标签（对齐基准 Low risk / Med risk / High risk 三档）。</summary>
    private static string RiskLabel(PermissionRiskBand band) => band switch
    {
        PermissionRiskBand.Low => "低风险",
        PermissionRiskBand.Medium => "中风险",
        _ => "高风险",
    };

    /// <summary>触发原因区行数（P5 — 规则内容 + /permissions 引导两行；无规则内容折叠为 0）。</summary>
    private int ReasonRows => string.IsNullOrEmpty(Coordinator.Request?.RuleContent) ? 0 : 2;

    /// <summary>反馈输入行数（P3 — Tab 展开输入框时占 1 行）。</summary>
    private int FeedbackRows => Coordinator.FeedbackInputActive ? 1 : 0;

    /// <summary>描述行数（空描述折叠为 0）。折行开关关时恒 1（旧单行骨架）；开时按 3 列缩进后的可用列宽折行。</summary>
    private string[] DescriptionLines(int width)
    {
        var description = Coordinator.Request?.Description;
        if (string.IsNullOrEmpty(description))
        {
            return [];
        }

        return MessageRenderer.WrapLongTextEnabled
            ? PermissionTextWrap.Wrap(description, Math.Max(1, width - ToolPermissionForms.CommandIndent))
            : [description];
    }

    /// <summary>形态区行数 — 按派生形态（Bash 命令折行数 + 警告行 / File 独立路径折行数 0/1 + patch / Fallback 0）。</summary>
    private int FormRows(int width) => Form(width) switch
    {
        { Kind: PermissionFormKind.Bash } form => form.CommandLines.Length + (form.DangerWarning is null ? 0 : 1),
        { Kind: PermissionFormKind.File } form => (NeedsSeparatePathRow(form) ? PathLines(form, width).Length : 0) + (form.HasPatchSummary ? 1 : 0),
        _ => 0,
    };

    /// <summary>File 形态独立路径折行（折行开关关时恒单行；开时按 3 列缩进后的可用列宽折行，宽字符 2 列）。</summary>
    private static string[] PathLines(ToolPermissionForm form, int width) =>
        form.FilePath is not { } path
            ? []
            : MessageRenderer.WrapLongTextEnabled
                ? PermissionTextWrap.Wrap(path, Math.Max(1, width - ToolPermissionForms.CommandIndent))
                : [path];

    /// <summary>选项折行超额行数（折行开关关时 0 — 三档选项各占 1 行已含在骨架 12 内；开时累加超出 1 行的部分）。</summary>
    private int OptionExtraRows(int width)
    {
        if (!MessageRenderer.WrapLongTextEnabled)
        {
            return 0;
        }

        var extra = 0;
        for (var i = 0; i < PermissionCoordinator.OptionCount; i++)
        {
            var lines = PermissionTextWrap.Wrap(OptionLabels[i], Math.Max(1, width - 5));
            extra += Math.Max(0, lines.Length - 1);
        }

        return extra;
    }

    /// <summary>Esc 提示折行结果（折行开关关时旧单行；开时按 1 列缩进后的可用列宽折行，每行统一补 1 列前导缩进）。</summary>
    private string[] EscHintLines(int width)
    {
        var text = BuildEscHintText();
        if (!MessageRenderer.WrapLongTextEnabled)
        {
            return [text];
        }

        var wrapped = PermissionTextWrap.Wrap(text.TrimStart(' '), Math.Max(1, width - 1));
        return wrapped.Length == 0 ? [" "] : wrapped.Select(static line => " " + line).ToArray();
    }

    /// <summary>Esc 提示折行超额行数（骨架 12 已含首行 Esc；折行开关关时恒 0；开时按折行结果超出 1 行的部分计入）。</summary>
    private int EscHintRows(int width) => Math.Max(0, EscHintLines(width).Length - 1);

    /// <summary>
    /// TASK221 — 独立路径行只在描述尚未包含该路径时出现。文件类提示由 PathPermissionChecker
    /// 生成「读取路径 {path} 需要用户确认。」，DeriveFile 又从同一句抽路径；两者必然重复。
    /// </summary>
    private bool NeedsSeparatePathRow(ToolPermissionForm form) =>
        form.FilePath is { } path
        && Coordinator.Request?.Description is { } description
        && !description.Contains(path, StringComparison.OrdinalIgnoreCase);

    /// <summary>派生形态数据（Request 就地派生 — 生命周期内不变；null 安全空串降级 Fallback）。</summary>
    private ToolPermissionForm Form(int width) =>
        ToolPermissionForms.Derive(Coordinator.Request?.ToolName ?? string.Empty, Coordinator.Request?.Description ?? string.Empty, width);

    /// <summary>渲染：按固定行序绘制（状态由 Coordinator 投影 — 挂起被清除时只画空 margin）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var request = Coordinator.Request;
        if (request is null)
        {
            return;
        }

        var form = ToolPermissionForms.Derive(request.ToolName, request.Description, frame.Width);
        var row = frame.Y + 1;
        Row(screen, frame, theme, row++, MessageRenderer.RenderPermissionBorder);
        MessageRenderer.RenderPermissionTitle(screen, DialogLayout.RowFrame(frame, row++), theme, form.Title);
        row++;
        // TASK107 — 工具行只显示（规范化后的）工具名：旧版把 description 塞进括号、
        // 紧接着描述行又整句重画，屏幕上同一句话出现两次。描述只由描述行承载。
        MessageRenderer.RenderPermissionToolLine(
            screen,
            DialogLayout.RowFrame(frame, row++),
            theme,
            ToolTitleFormatter.CanonicalName(request.ToolName));
        if (!string.IsNullOrEmpty(request.Description))
        {
            foreach (var line in DescriptionLines(frame.Width))
            {
                MessageRenderer.RenderPermissionDescription(screen, DialogLayout.RowFrame(frame, row++), theme, line);
            }
        }

        RenderFormRegion(screen, frame, theme, ref row, form, NeedsSeparatePathRow(form));
        RenderReasonRegion(screen, frame, ref row, request);
        RenderExplanationRegion(screen, frame, theme, ref row);

        row++;
        MessageRenderer.RenderPermissionQuestion(screen, DialogLayout.RowFrame(frame, row++), theme);
        for (var i = 0; i < PermissionCoordinator.OptionCount; i++)
        {
            var focused = i == Coordinator.FocusIndex;
            var labelLines = OptionLabelLines(i, frame.Width);
            MessageRenderer.RenderPermissionOption(screen, DialogLayout.RowFrame(frame, row++), theme, i, labelLines[0], focused);
            for (var c = 1; c < labelLines.Length; c++)
            {
                RenderOptionContinuation(screen, DialogLayout.RowFrame(frame, row++), theme, labelLines[c], focused);
            }

            if (focused && Coordinator.FeedbackInputActive)
            {
                RenderFeedbackInput(screen, DialogLayout.RowFrame(frame, row++), theme);
            }
        }

        row++;
        var hintLines = EscHintLines(frame.Width);
        foreach (var line in hintLines)
        {
            RenderEscHintLine(screen, DialogLayout.RowFrame(frame, row++), line);
        }
    }

    /// <summary>形态区渲染（S8）— Bash：命令折行 dim + 危险警告 warning 色 / File：独立路径（描述已含则省）+ patch 摘要；Fallback 跳过。</summary>
    private static void RenderFormRegion(Screen screen, Rect frame, Theme theme, ref int row, ToolPermissionForm form, bool renderFilePath)
    {
        if (form.Kind == PermissionFormKind.Bash)
        {
            var commandStyle = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
            foreach (var line in form.CommandLines)
            {
                RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), commandStyle, line);
            }

            if (form.DangerWarning is { } warning)
            {
                RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Warning }), warning);
            }
        }
        else if (form.Kind == PermissionFormKind.File)
        {
            if (renderFilePath)
            {
                foreach (var line in PathLines(form, frame.Width))
                {
                    RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), 0, line);
                }
            }
            if (form.HasPatchSummary)
            {
                RenderPatchSummary(screen, DialogLayout.RowFrame(frame, row++), theme, form.PatchAdded, form.PatchRemoved);
            }
        }
    }

    /// <summary>
    /// 触发原因区渲染（TASK069-P5）— 对齐基准 <c>components/permissions/PermissionRuleExplanation.tsx</c>：
    /// 该组件是「原因句 + dim 配置引导」两行的竖排 Box（:109 <c>marginBottom={1}</c> 即后置一空行，
    /// 由本项既有的 paddingY 空行承担）。<c>rule</c> 分支（:39-43）措辞为
    /// <c>Permission rule &lt;规则&gt; requires confirmation for this &lt;toolType&gt;.</c> +
    /// <c>/permissions to update rules</c>；无 reason 时整区 <c>return null</c>（:86-88）——
    /// 与本实现的「空规则内容折叠为 0 行」同义。
    /// <para>**未移植分支（本仓库无对应来源，不编造）**：<c>hook</c>（:44-52，引导 <c>/hooks to update</c>）、
    /// <c>workingDir</c>（:59-63）、<c>safetyCheck</c>/<c>other</c>（:53-58，无引导）、
    /// <c>classifier</c>（:25-37，BASH_CLASSIFIER 特性门内）。C# 权限检查目前只有 WebFetch 会给出
    /// 结构化规则内容（<c>domain:hostname</c>），其余待确认没有可指名的规则。</para>
    /// <para>引导行恒显示：基准只在 <c>rule.source === 'policySettings'</c> 时隐藏（企业策略改不动），
    /// 而本仓库权限规则只有本地 settings 一个来源。</para>
    /// </summary>
    private static void RenderReasonRegion(Screen screen, Rect frame, ref int row, PermissionRequest request)
    {
        if (string.IsNullOrEmpty(request.RuleContent))
        {
            return;
        }

        RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), 0, $"触发原因: {request.ToolName}({request.RuleContent})");
        RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true })), "/permissions 更新规则");
    }

    /// <summary>
    /// 解释区渲染（P4 — 对齐基准 <c>PermissionExplanation.tsx</c> 三态）：加载态「空行 + 正在生成解释…」，
    /// 不可用「空行 + dim 解释不可用」，就绪态「空行 + 解释 / 空行 + 为什么 / 空行 + 风险等级: 一句话」。
    /// <para>与基准的差异（如实记录）：基准加载态是逐字符 shimmer 高亮，本实现用 dim 文本 + 三点循环动画
    /// （<see cref="AnimTimeMs"/> 驱动）—— 终端逐字符高亮需要在 Screen 上逐 cell 重绘，收益与复杂度不成比例。</para>
    /// </summary>
    private void RenderExplanationRegion(Screen screen, Rect frame, Theme theme, ref int row)
    {
        var phase = Coordinator.ExplanationPhase;
        if (phase == PermissionExplanationPhase.Hidden)
        {
            return;
        }

        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
        row++;
        if (phase == PermissionExplanationPhase.Loading)
        {
            RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), dim, $"正在生成解释{LoadingDots()}");
            return;
        }

        if (phase == PermissionExplanationPhase.Unavailable || Coordinator.Explanation is null)
        {
            RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), dim, "解释不可用");
            return;
        }

        var view = Coordinator.Explanation;
        foreach (var line in ExplanationLines(frame.Width, view.Explanation))
        {
            RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), 0, line);
        }

        row++;
        foreach (var line in ExplanationLines(frame.Width, view.Reasoning))
        {
            RenderIndentedLine(screen, DialogLayout.RowFrame(frame, row++), 0, line);
        }

        row++;
        RenderRiskLine(screen, DialogLayout.RowFrame(frame, row), theme, view);
        row++;
    }

    /// <summary>风险行渲染 — 等级标签按档上色（低=成功/中=警告/高=错误），后接一句话风险；
    /// 超宽时整行（含标签）一起折行，续行只画文本 —— 与 <see cref="MeasureHeight"/> 用同一折行输入，
    /// 行数不会漂移。极窄宽度下标签自身被折开时不拆色（整行标色），保证不丢字。</summary>
    private static void RenderRiskLine(Screen screen, Rect frame, Theme theme, PermissionExplanationView view)
    {
        var labelStyle = screen.Styles.GetOrAdd(new TextStyle {
            Foreground = view.RiskBand switch
            {
                PermissionRiskBand.Low => theme.Success,
                PermissionRiskBand.Medium => theme.Warning,
                _ => theme.Error,
            },
        });
        var label = RiskLabel(view.RiskBand) + ": ";
        var lines = PermissionTextWrap.Wrap(RiskLine(view), Math.Max(1, frame.Width - ToolPermissionForms.CommandIndent));
        for (var i = 0; i < lines.Length; i++)
        {
            var lineFrame = i == 0 ? frame : frame with { Y = frame.Y + i };
            var col = screen.WriteText(lineFrame.Y, lineFrame.X, new string(' ', ToolPermissionForms.CommandIndent), 0, lineFrame.Right);
            if (i > 0 || !lines[i].StartsWith(label, StringComparison.Ordinal))
            {
                var style = i == 0 ? labelStyle : 0;
                screen.WriteText(lineFrame.Y, col, lines[i], style, lineFrame.Right);
                continue;
            }

            col = screen.WriteText(lineFrame.Y, col, label, labelStyle, lineFrame.Right);
            screen.WriteText(lineFrame.Y, col, lines[i].AsSpan(label.Length), 0, lineFrame.Right);
        }
    }

    /// <summary>加载动画点（三点循环 — 由 50ms 动画时钟推进，与全实例同相位）。
    /// TASK427 — reduced motion 时静态显示 "..."，不再循环增减点数。</summary>
    private string LoadingDots() => TuiMotion.ReducedMotionEnabled
        ? "..."
        : new('.', (int)(AnimTimeMs / 300 % 4));

    /// <summary>动画时钟（<see cref="IAnimatable"/> — ReplShell 每拍注入）。</summary>
    public long AnimTimeMs { get; set; }

    /// <summary>缩进行渲染 — 3 空格缩进 + 指定样式整行文本。</summary>
    private static void RenderIndentedLine(Screen screen, Rect frame, int style, string text) =>
        screen.WriteText(frame.Y, frame.X, $"{new string(' ', ToolPermissionForms.CommandIndent)}{text}", style, frame.Right);

    /// <summary>patch 摘要渲染 — "+N" Success 色 + " -M" Error 色（对齐 diff 惯例；删除为 0 时只显示新增）。</summary>
    private static void RenderPatchSummary(Screen screen, Rect frame, Theme theme, int added, int removed)
    {
        var addedStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Success });
        var removedStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Error });
        screen.WriteText(frame.Y, frame.X, new string(' ', ToolPermissionForms.CommandIndent), 0, frame.Right);
        var col = screen.WriteText(frame.Y, frame.X + ToolPermissionForms.CommandIndent, $"+{added}", addedStyle, frame.Right);
        if (removed > 0)
        {
            col = screen.WriteText(frame.Y, col, " ", 0, frame.Right);
            screen.WriteText(frame.Y, col, $"-{removed}", removedStyle, frame.Right);
        }
    }

    /// <summary>
    /// 底部提示文本 — 基准 "Esc to cancel"，合并数字键快速选择 / ↑↓ 选择 / Enter 确认说明；
    /// 可选追加两项：①解释开关打开时 <c>ctrl+e</c> 提示（P4 — 展开时改说「收起解释」，与键的实际效果一致；
    /// 关闭时不出现，对齐基准 <c>useKeybinding isActive</c>）；②焦点档支持反馈时 <c>Tab</c> 说明（P3）。
    /// </summary>
    private string BuildEscHintText()
    {
        var text = " Esc 取消";
        if (Coordinator.ExplanationEnabled)
        {
            text += Coordinator.ExplanationVisible ? " · ctrl+e 收起解释" : " · ctrl+e 解释";
        }
        if (Coordinator.FocusSupportsFeedback)
        {
            text += Coordinator.FeedbackInputActive
                ? $" · Tab 收起说明（{Coordinator.Feedback.Length} 字）"
                : " · Tab 修改说明";
        }

        // 上下文相关键位优先渲染（窄终端先保住 ctrl+e / Tab 提示），数字/方向/Enter 作为通用提示随后。
        text += " · 数字键 快速选择 · ↑↓ 选择 · Enter 确认";
        return text;
    }

    /// <summary>Esc 提示行渲染 — dim 整行（折行续行同 1 列缩进）。</summary>
    private static void RenderEscHintLine(Screen screen, Rect frame, string text) =>
        screen.WriteText(frame.Y, frame.X, text, screen.Styles.GetOrAdd(TuiTypography.Hint(new TextStyle { Dim = true })), frame.Right);

    /// <summary>选项标签折行（折行开关关时恒单行；开时按标签列 5 列后的可用列宽折行，至少 1 行）。</summary>
    private string[] OptionLabelLines(int index, int width)
    {
        var label = OptionLabels[index];
        return MessageRenderer.WrapLongTextEnabled
            ? PermissionTextWrap.Wrap(label, Math.Max(1, width - 5))
            : [label];
    }

    /// <summary>选项续行渲染 — 标签列 5 列对齐，焦点档沿用 suggestion 色、非焦点默认色。</summary>
    private static void RenderOptionContinuation(Screen screen, Rect frame, Theme theme, string text, bool focused)
    {
        var style = focused
            ? screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = theme.Suggestion }))
            : 0;
        screen.WriteText(frame.Y, frame.X, new string(' ', 5), 0, frame.Right);
        screen.WriteText(frame.Y, frame.X + 5, text, style, frame.Right);
    }

    /// <summary>反馈输入行渲染（P3）— 与选项标签同列（5 列缩进）：有内容走默认样式 + 尾随光标「_」，
    /// 空内容走 dim 占位文案（按焦点档区分 accept/reject 两套措辞）。</summary>
    private void RenderFeedbackInput(Screen screen, Rect frame, Theme theme)
    {
        const int labelColumn = 5;
        if (Coordinator.Feedback.Length == 0)
        {
            screen.WriteText(frame.Y, frame.X, $"{new string(' ', labelColumn)}{Coordinator.FeedbackPlaceholder}", screen.Styles.GetOrAdd(TuiTypography.Hint(new TextStyle { Dim = true })), frame.Right);
            return;
        }

        var col = screen.WriteText(frame.Y, frame.X, new string(' ', labelColumn), 0, frame.Right);
        col = screen.WriteText(frame.Y, col, Coordinator.Feedback, 0, frame.Right);
        screen.WriteText(frame.Y, col, "_", screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Suggestion }), frame.Right);
    }

    /// <summary>单行 frame（Y 为该渲染行，高度 1）。</summary>

    /// <summary>无边框参数的单行渲染转发。</summary>
    private static void Row(Screen screen, Rect frame, Theme theme, int row, Action<Screen, Rect, Theme> render) =>
        render(screen, DialogLayout.RowFrame(frame, row), theme);
}
