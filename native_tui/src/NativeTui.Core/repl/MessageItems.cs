namespace NativeTui.Core.Repl;

/// <summary>
/// 消息滚动项 — MessageRenderer 四种消息的 IScrollItem 适配器。
/// 每项 = marginTop 1（基准 addMargin）+ 正文 1 行；裁剪由 Screen 越界忽略实现。
/// </summary>

/// <summary>transcript `/` 搜索文本匹配（M8-3）— 消息项暴露可搜索文本（大小写不敏感）。</summary>
public interface ITextMatchable
{
    /// <summary>是否包含查询文本。</summary>
    bool ContainsText(string query);
}

/// <summary>用户消息项（整行灰底 + ❯ subtle + 正文；TASK423 长文本/多行按列宽折行，开关 <c>Message.UserWrapLines</c>）。</summary>
public sealed class UserMessageItem(string text) : IScrollItem, ICursorNavigable, ITextMatchable
{
    /// <summary>用户正文全文（复制/搜索/排队断言面 — 保留原文，不受显示截断影响）。</summary>
    public string Text => text;

    /// <summary>显示文本（TASK069-M6）：超 10k 截断为 head + `…截断…` + tail，避免大文件管道输入逐帧渲染卡顿。
    /// 仅用于渲染；Text 保持全文供复制/搜索。开关关闭（<c>Message.UserWrapLines</c>=0）时其中换行由 RenderUser 折叠为空格。</summary>
    public string DisplayText => UserMessageTruncator.Truncate(text);

    /// <summary>鼠标悬停态（TASK418 C-20）：悬停为真时 <see cref="MessageRenderer.RenderUser"/> 整行背景切
    /// <c>UserMessageBackgroundHover</c>。接线点说明：MouseController.TryHandleHover 目前未覆盖用户消息项，
    /// 渲染侧先消费本字段，悬停命中回填由 hover 链路补齐（见任务报告「需要主代理补的改动」）。</summary>
    public bool IsHovered { get; set; }

    /// <summary>折行结果缓存（按帧宽；<see cref="MeasureHeight"/> 与 <see cref="Render"/> 共用同一份行集，
    /// 保证测高与实际渲染行数一致，避免滚动区后续消息被压叠）。</summary>
    private string[]? _bodyLines;

    /// <summary>缓存对应宽度（-1 = 未计算）。</summary>
    private int _bodyLinesWidth = -1;

    /// <summary>内容高度 = margin 1 + 折行后正文行数（开关 <c>Message.UserWrapLines</c>=0 时回退旧单行 1 行）。</summary>
    public int MeasureHeight(int width) => 1 + BodyLines(width).Length;

    /// <summary>margin 行留空，正文从 frame.Y+1 起按折行行数逐行渲染（显示截断后的 DisplayText）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var bodyLines = BodyLines(frame.Width);
        MessageRenderer.RenderUser(screen, frame with { Y = frame.Y + 1, Height = bodyLines.Length }, theme, DisplayText, IsHovered);
    }

    /// <summary>按帧宽折行后的正文行（测量与渲染同源；开关关闭时回退单行空串，高度保持旧 1 行）。</summary>
    private string[] BodyLines(int width)
    {
        if (TuiParams.GetInt("Message.UserWrapLines") == 0)
        {
            return [string.Empty];
        }

        if (_bodyLines is not null && _bodyLinesWidth == width)
        {
            return _bodyLines;
        }

        _bodyLinesWidth = width;
        _bodyLines = MessageRenderer.WrapUserLines(DisplayText, width).ToArray();
        return _bodyLines;
    }

    /// <summary>正文匹配（基于全文，不受显示截断影响）。</summary>
    public bool ContainsText(string query) => text.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>TASK069-M1 对齐基准 HighlightedThinkingText.tsx:24：消息操作选中时 ❯ 前缀
    /// 由 subtle 提升为 suggestion 前景（正文前景不变）。❯ 画在 frame.Y+1 / frame.X（margin 行留空）。</summary>
    public void RenderSelectedAccent(Screen screen, Rect frame, Theme theme) {
        var pointer = screen[frame.Y + 1, frame.X];
        if (pointer.Value != new Rune(Figures.Pointer[0])) {
            return;
        }
        screen[frame.Y + 1, frame.X] = pointer with
        {
            StyleId = screen.Styles.GetOrAdd(screen.Styles.Get(pointer.StyleId) with { Foreground = theme.Suggestion }),
        };
    }
}

/// <summary>助手文本消息项（● text 色 + 正文）。TASK062 结构化：思考时长 &gt; 0 时正文上方渲染
/// dim 思考摘要行（∴ 思考 · ctrl+o 展开推理 — 时长归 spinner 行 "thought for Ns"）；ThinkingContent 非空支持 Ctrl+O 展开 CoT 全文
///（展开态 ▾ + dim 缩进逐行）；MessageId 会话序号（定位/对账，UI 不显示）。</summary>
public sealed class AssistantMessageItem(string text, int thinkingDurationMs = 0, string? thinkingContent = null, int messageId = 0, bool thinkingRedacted = false) : IScrollItem, ICursorNavigable, ITextMatchable
{
    /// <summary>思考内容行数上限守卫（超限折叠为截断提示 — CoT 刷屏防护）。</summary>
    private static readonly int MaxThinkingLines = TuiParams.GetInt("MessageItems.MaxThinkingLines"); // yaml默认 200

    /// <summary>正文（宿主反馈消息断言面 — M7-6 模型切换反馈等）。</summary>
    public string Text => text;

    /// <summary>思考总时长 ms（0 = 无思考不渲染思考行）。</summary>
    public int ThinkingDurationMs => thinkingDurationMs;

    /// <summary>CoT 全文（null = 无内容不可展开）。</summary>
    public string? ThinkingContent => thinkingContent;

    /// <summary>思考被服务端脱敏（TASK069 #18 — 无 CoT 文本；默认交互视图不渲染思考行，
    /// transcript/verbose 由 TranscriptLines 投影 "✻ Thinking…" 存根，对齐基准 redacted_thinking）。</summary>
    public bool ThinkingRedacted => thinkingRedacted;

    /// <summary>消息序号（会话级 — Ctrl+O 定位/transcript 对账）。</summary>
    public int MessageId => messageId;

    /// <summary>命中标识 — 含思考摘要时支持鼠标左键点击原地展开/收起思考块。</summary>
    public string? HitTestId => HasThinkingSummary ? $"thinking:msg:{messageId}" : null;

    /// <summary>思考块展开态（Ctrl+O 切换 — Toggle）。</summary>
    public bool IsThinkingExpanded { get; private set; }

    /// <summary>切换思考块展开态（有 CoT 才有效；高度变化由下次 MeasureHeight 反映）。</summary>
    public void ToggleThinking() {
        if (thinkingContent is { Length: > 0 }) {
            IsThinkingExpanded = !IsThinkingExpanded;
        }
    }

    /// <summary>内容高度 = margin 1 + 正文折行行数（含多行命令输出与超宽软折）+ 思考摘要行（有思考内容且未脱敏）+ CoT 行数（展开态，含截断守卫）。</summary>
    public int MeasureHeight(int width) =>
        1
        + Math.Max(1, MessageRenderer.WrapAssistantLines(text, width).Count)
        + (HasThinkingSummary ? 1 : 0)
        + (IsThinkingExpanded ? CountThinkingLines() : 0);

    /// <summary>思考摘要行可见性 — 时长 &gt; 0（正常计时）或 CoT 全文非空（极快响应时长结算为 0ms 时
    /// 仍须给出可展开入口，否则思考块在默认视图整块消失、只能 ctrl+o 转录里找到）；脱敏思考不渲染。</summary>
    private bool HasThinkingSummary => !thinkingRedacted && (thinkingDurationMs > 0 || thinkingContent is { Length: > 0 });

    /// <summary>margin 行留空 → 思考摘要行（有思考且未脱敏）→ CoT 全文（展开态）→ 正文。</summary>
    public void Render(Screen screen, Rect frame, Theme theme) {
        var row = frame.Y + 1;
        if (HasThinkingSummary) {
            MessageRenderer.RenderThinkingSummary(screen, frame with { Y = row++, Height = 1 }, theme, thinkingDurationMs, IsThinkingExpanded);
        }

        if (IsThinkingExpanded && thinkingContent is { Length: > 0 }) {
            var lines = CountThinkingLines();
            MessageRenderer.RenderExpandedThinkingContent(screen, frame with { Y = row, Height = lines }, theme, TruncateThinking());
            row += lines;
        }

        var textLines = MessageRenderer.WrapAssistantLines(text, frame.Width);
        MessageRenderer.RenderAssistant(screen, frame with { Y = row, Height = textLines.Count }, theme, textLines);
    }

    /// <summary>CoT 展开行数（含超限截断行）。</summary>
    private int CountThinkingLines() => TruncateThinking().Split('\n').Length;

    /// <summary>CoT 截断守卫 — 超行数上限时截断并附提示行。</summary>
    private string TruncateThinking() {
        if (thinkingContent is not { Length: > 0 })
            return string.Empty;

        var lines = thinkingContent.Split('\n');
        return lines.Length > MaxThinkingLines
            ? string.Join("\n", lines[..MaxThinkingLines]) + $"\n… 思考内容超 {MaxThinkingLines} 行已截断"
            : thinkingContent;
    }

    /// <summary>正文 + CoT 匹配（transcript 搜索）。</summary>
    public bool ContainsText(string query) =>
        text.Contains(query, StringComparison.OrdinalIgnoreCase)
        || (thinkingContent?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
}

/// <summary>
/// 工具调用消息项（● + bold 工具名 + (参数摘要)）。标题行摘要构造期派生缓存
/// （ToolTitleFormatter — 每帧渲染零 JSON 解析）：Bash 命令 2 行/160 字符截断+多行显示语义
///（截断尾 …，续行缩进对齐参数列）；Read/Write/Edit 路径；Grep/Glob pattern+path 引号包裹；
/// Edit 显示名 Create/Update 派生（old_string 空 = Create）。Args 纯文本降级原文（兼容模拟引擎）。
/// IToolCallInfo — 消息操作域复制面契约（ToolName/Args 公开 — CopyTextExtractor 主参数提取接线）。
/// ITextMatchable — transcript 搜索匹配（toolName/args，M8-3）。
/// </summary>
/// <summary>工具调用状态（TASK069-M2 — 对齐基准 ToolUseLoader 的 isUnresolved/isError 两轴：
/// Pending = 未决（● dim + 闪烁）/ Success（● success 色）/ Error（● error 色））。</summary>
public enum ToolCallStatus
{
    /// <summary>执行中（未决）— ● 默认前景 + dim + 600ms 方波闪烁。</summary>
    Pending = 0,

    /// <summary>成功完成 — ● success 色恒亮。</summary>
    Success,

    /// <summary>失败 — ● error 色恒亮。</summary>
    Error,
}

public sealed class ToolCallItem : IScrollItem, ICursorNavigable, IToolCallInfo, ITextMatchable, IAnimatable
{
    private static int _toolCallHitIdCounter;

    /// <summary>命中标识 — 点击工具调用行可原地展开/收起紧随其后的工具结果。</summary>
    public string? HitTestId { get; }

    /// <summary>显示工具名（Edit Create/Update 派生后的标题行名称）。</summary>
    private readonly string _displayToolName;

    /// <summary>派生后的参数摘要（多行命令含 \n — 高度与渲染按行拆分）。</summary>
    private readonly string _displayArgs;

    /// <summary>构造期拆分的标题行缓存（渲染/测量共享 — 50ms 帧拍零重复 Split）。</summary>
    private readonly string[] _displayLines;

    /// <summary>构造：派生显示名（Edit → Create/Update）+ 参数摘要 + 行拆分（一次性缓存）。</summary>
    public ToolCallItem(string toolName, string args)
    {
        HitTestId = $"tool-call:{Interlocked.Increment(ref _toolCallHitIdCounter)}";
        ToolName = toolName;
        Args = args;
        _displayToolName = ToolTitleFormatter.DisplayToolName(toolName, args);
        _displayArgs = ToolTitleFormatter.Format(toolName, args);
        _displayLines = _displayArgs.Split('\n');
    }

    /// <summary>工具名（引擎侧原名 — 测试断言面）。</summary>
    public string ToolName { get; }

    /// <summary>原始参数串（引擎侧原样 — 测试断言面）。</summary>
    public string Args { get; }

    /// <summary>显示工具名（Edit Create/Update 派生后的标题行名称）。</summary>
    public string DisplayToolName => _displayToolName;

    /// <summary>派生后的参数摘要（多行命令含 \n — 高度与渲染按行拆分）。</summary>
    public string DisplayArgs => _displayArgs;

    /// <summary>执行状态（TASK069-M2 — ● 颜色/闪烁依据；Driver 在 tool_result 到达时回填）。</summary>
    public ToolCallStatus Status { get; set; } = ToolCallStatus.Pending;

    /// <summary>动画时钟（ReplShell 每 50ms 广播 — 仅 Pending 态 ● 闪烁消费）。</summary>
    public long AnimTimeMs { get; set; }

    /// <summary>鼠标悬停态（hover 命中时在首行叠加下划线提示可点击展开结果）。</summary>
    public bool IsHovered { get; set; }

    /// <summary>内容高度 = margin 1 + 标题行数（单行参数 1 + 多行命令续行数）。</summary>
    public int MeasureHeight(int width) => 1 + _displayLines.Length;

    /// <summary>渲染：margin 留空 → 标题行（多行命令按行拆分渲染，续行缩进对齐参数列）；
    /// ● 状态色/闪烁按 <see cref="Status"/> 与 <see cref="AnimTimeMs"/> 施加。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        MessageRenderer.RenderToolCall(
            screen,
            frame with { Y = frame.Y + 1, Height = _displayLines.Length },
            theme,
            _displayToolName,
            _displayArgs,
            isActive: Status == ToolCallStatus.Pending,
            hasError: Status == ToolCallStatus.Error,
            animTimeMs: AnimTimeMs);
        if (IsHovered && frame.Y + 1 < screen.Rows)
        {
            ApplyRowUnderline(screen, frame.Y + 1, frame.X, frame.Right);
            const string hint = "▸ 点击展开";
            var hintCol = frame.Right - hint.Length - 1;
            if (hintCol > frame.X + 24)
            {
                var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true, Underline = true });
                screen.WriteText(frame.Y + 1, hintCol, hint, dim, frame.Right);
            }
        }
    }

    internal static void ApplyRowUnderline(Screen screen, int row, int startCol, int rightBound)
    {
        var bound = Math.Min(rightBound, screen.Cols);
        for (var col = Math.Max(0, startCol); col < bound; col++)
        {
            var cell = screen[row, col];
            if (cell.Width == CellWidth.SpacerTail) continue;
            var existing = screen.Styles.Get(cell.StyleId);
            if (existing.Underline) continue;
            screen[row, col] = cell with { StyleId = screen.Styles.GetOrAdd(existing with { Underline = true }) };
        }
    }

    /// <summary>工具名 + 参数匹配。</summary>
    public bool ContainsText(string query) =>
        ToolName.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Args.Contains(query, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 工具结果消息项 — 统一四段渲染契约（S1 数据源：ToolResult 事件 RawOutput + HiddenLines）：
/// margin 1 → summary 行（"  ⎿  " dim 前缀 + 默认正文，空 summary 不占行）
/// → patch 块（非空时 — 沿用 StructuredDiff 形态：4 空格缩进 hunk 预览，超 10 行折叠提示）
/// → RawOutput 折叠块（Bash 3 行 / Write 10 行按 PreviewLimit；HiddenLines 引擎侧算好 TUI 直接换算：
/// 差 1 行特例直接显示剩余全部不出提示（terminal.ts L44-54）、≥2 行出 "… +N lines (ctrl+o)" dim 提示、
/// trim 后空显示 "(No output)" dim、summary 空时首输出行与 ⎿ 前缀同行）
/// → 展开态（SetExpanded/ToggleExpand — M8-4 交互统一）patch + RawOutput 全量渲染
/// （ctrl+o 消费完整数据；rawOutput 由 bridge 投影携带，常见输出全量，超 64K 上限时尾部附截断注记；
/// MeasureHeight 随展开态变化 — ScrollBox 每帧全量重渲自动生效，无需失效通知）。
/// 单参构造 = 纯摘要旧形态（无 patch/输出 — 排队反馈等场景兼容）。
/// </summary>
public sealed class ToolResultItem : IScrollItem, ICursorNavigable, ITextMatchable
{

    private static int _hitIdCounter;

    /// <summary>命中标识（TASK079 — 鼠标点击原地展开/收起完整输出；实例序号稳定）。</summary>
    public string? HitTestId { get; }

    /// <summary>构造期拆分的输出行缓存（渲染/测量共享 — 50ms 帧拍零重复 Split；null/空输出为空数组）。</summary>
    private readonly string[] _outputLines;

    /// <summary>逐行注入标记（TASK181 D5 — 与 <see cref="_outputLines"/> 同长；空数组 = 无注入块）。</summary>
    private readonly bool[] _injectedRows;

    /// <summary>gutter 行号位数（TASK066 F1 — 全 patch 统一宽；0 = 畸形 hunk 头无行号降级无 gutter 列）。</summary>
    private readonly int _gutterDigits;

    /// <summary>构造期推导的各 hunk 各行单列行号（TASK066 F1 — 渲染帧拍零解析；外层索引与 Patch 对齐）。</summary>
    private readonly int?[][] _lineNumbers;

    /// <summary>构造期预高亮的各 hunk 各行 token 色段（TASK066 F1 — null = 无高亮能力/语言不支持全降级）。</summary>
    private readonly IReadOnlyList<HighlightSpan>?[][]? _syntaxSpans;

    /// <summary>错误块行缓存（TASK069-M5 — 归一后的错误内容按行拆分；错误形态唯一显示数据源）。</summary>
    private readonly string[] _errorLines;

    /// <summary>摘要渲染行（TASK107 — resultText 常为多行输出，摘要只渲染首个非空行；
    /// 多行内容由 rawOutput 折叠块承载。原文仍完整保留在 <see cref="Summary"/>）。</summary>
    private readonly string _summaryLine;

    /// <summary>纯摘要形态（旧调用兼容 — 排队反馈/未登录提示等无输出场景）。</summary>
    public ToolResultItem(string text) : this(text, null, null, 0)
    {
    }

    /// <summary>
    /// 统一契约构造（S1 Driver 消费）：summary 结果摘要 / patch 结构化补丁（非空走 diff 渲染）/
    /// rawOutput 原始终端输出（折叠数据源，item 持有全量供展开）/ hiddenLines 引擎侧算好的隐藏行数 /
    /// previewLimit 预览上限（Bash=3 默认、Write=10 由 Driver 传 ToolFoldingPolicy.MaxWritePreviewLines）/
    /// codeHighlighter 代码高亮插件（TASK066 F1 — null = 高亮禁用降级纯 diff 色，对齐
    /// MarkdownMessageItem(document, highlighter) 注入先例）/
    /// isError 错误形态（TASK069-M5 — 对齐基准 FallbackToolUseErrorMessage：归一为 `Error: ` 前缀的
    /// error 色块，最多 MaxErrorRenderLines 行 + 展开引导；错误块取 RawOutput 全量，摘要仅单行兜底）。
    /// 构造期预计算 gutter 行号 + 语法色段（ToolCallItem._displayLines 先例 — 渲染帧拍零推导成本）。
    /// </summary>
    public ToolResultItem(string summary, DiffHunk[]? patch, string? rawOutput, int hiddenLines,
        int? previewLimit = null,
        ICodeHighlighter? codeHighlighter = null,
        bool isError = false)
    {

        HitTestId = $"tool-result:{Interlocked.Increment(ref _hitIdCounter)}";
        Summary = summary;
        Patch = patch;
        Stats = patch is { Length: > 0 } ? DiffStats.From(patch) : null;
        RawOutput = rawOutput;
        HiddenLines = hiddenLines;
        PreviewLimit = previewLimit ?? ToolFoldingPolicy.MaxToolOutputLines;
        IsError = isError;
        _outputLines = SplitRawOutput(rawOutput);
        // TASK181 D5 — 逐行标记引擎注入（`<system-reminder>…`）：渲染时弱化，
        // 避免读者把"给模型的说明"当成文件/命令的真实输出。
        _injectedRows = EngineInjection.Contains(rawOutput) ? EngineInjection.MarkLines(_outputLines) : [];
        _gutterDigits = patch is { Length: > 0 } ? DiffGutter.GutterDigits(patch) : 0;
        _lineNumbers = patch is { Length: > 0 } ? patch.Select(DiffGutter.AssignLineNumbers).ToArray() : [];
        _syntaxSpans = HighlightPatchLines(patch, codeHighlighter, summary);
        _errorLines = isError ? SplitErrorLines(ErrorText) : [];
        // TASK108 P13 — 引擎错误摘要常是 `Error: {ToolErrorJson}`（数据面给模型解析的结构），
        // 展示层只取 message（原文完整保留在 Summary，搜索/导出不受影响）
        _summaryLine = FirstNonEmptyLine(ToolErrorJsonText.Humanize(summary));
    }

    /// <summary>结果摘要（首行 ⎿ 正文；空串不占行）。</summary>
    public string Summary { get; }

    /// <summary>结果正文（Summary 别名 — 既有测试断言面复用）。</summary>
    public string Text => Summary;

    /// <summary>结构化补丁 hunks（null = 无补丁不渲染 diff 块）。</summary>
    public DiffHunk[]? Patch { get; }

    /// <summary>diff 统计（TASK069-M3 — 有 patch 时归纳；空 patch / 无 patch 为 null）。
    /// 统计行取代引擎摘要成为结果首行（基准 FileEditToolUpdatedMessage 只显示增删统计）。</summary>
    public DiffStats? Stats { get; }

    /// <summary>结果首行文本（有统计用统计文案，否则引擎摘要首行）— 渲染/导出/搜索共用同一份。
    /// TASK108 P13 — 展示面返回已归一的首行（错误 JSON 取 message），<see cref="Summary"/> 仍保留原文。
    /// 引擎摘要恰为 RawOutput 前缀时抑制为空：多行结果摘要与首输出行重复（Bash 摘要取结果前 200 字符），
    /// 抑制后首输出行与 ⎿ 同行（对齐基准 BashToolResultMessage：stdout 即 content 无独立摘要行）。</summary>
    public string DisplaySummary => Stats is { IsEmpty: false } stats
        ? stats.ToText()
        : SummaryRepeatsRawOutputPrefix ? string.Empty : _summaryLine;

    /// <summary>摘要渲染行（TASK107 — 首个非空行；transcript 投影与主屏渲染共用同一份）。</summary>
    public string SummaryLine => _summaryLine;

    /// <summary>引擎摘要是否为 RawOutput 的前缀（截断摘要尾 "..." 先剥离再比较）。</summary>
    private bool SummaryRepeatsRawOutputPrefix {
        get {
            if (RawOutput is not { Length: > 0 } raw || _summaryLine.Length == 0) {
                return false;
            }

            var candidate = _summaryLine.EndsWith("...", StringComparison.Ordinal) ? _summaryLine[..^3] : _summaryLine;
            return candidate.Length > 0 && raw.StartsWith(candidate, StringComparison.Ordinal);
        }
    }

    /// <summary>摘要折行缓存 — 按帧宽缓存，<see cref="MeasureHeight"/> 与 <see cref="Render"/> 必须同行数。</summary>
    private string[]? _summaryLines;

    /// <summary>摘要折行缓存对应帧宽（-1 = 未计算）。</summary>
    private int _summaryLinesWidth = -1;

    /// <summary>摘要行数（diff 统计恒 1 行；纯文本按帧宽折行 — 长反馈此前被硬裁丢尾句）。</summary>
    private int SummaryRowCount(int width) => Stats is { IsEmpty: false } ? 1 : SummaryLines(width).Length;

    /// <summary>按帧宽折行后的摘要行（空摘要 = 0 行）。</summary>
    private string[] SummaryLines(int width)
    {
        if (DisplaySummary.Length == 0)
        {
            return [];
        }

        if (_summaryLines is not null && _summaryLinesWidth == width)
        {
            return _summaryLines;
        }

        _summaryLinesWidth = width;
        _summaryLines = MessageRenderer.WrapToolResultLines(DisplaySummary, width);
        return _summaryLines;
    }

    /// <summary>原始终端输出全量（null = 无输出块；展开态消费完整数据 — ctrl+o）。</summary>
    public string? RawOutput { get; }

    /// <summary>引擎侧算好的隐藏行数（0 = 无折叠全量显示）。</summary>
    public int HiddenLines { get; }

    /// <summary>输出预览行数上限（Bash 3 / Write 10）。</summary>
    public int PreviewLimit { get; }

    /// <summary>错误形态（TASK069-M5 — true 走 error 色块渲染，摘要行/输出折叠块让位）。</summary>
    public bool IsError { get; }

    /// <summary>错误块全文（归一后带 `Error: ` 前缀 — 原始输出优先，摘要仅单行兜底；
    /// 渲染与 transcript 投影共用同一份内容；TASK108 P13 再经 JSON 展示归一）。</summary>
    public string ErrorText => ToolErrorJsonText.Humanize(ToolErrorText.Normalize(RawOutput ?? Summary));

    /// <summary>错误块渲染行数 — 展开态全量；折叠态 MaxErrorRenderLines 上限。</summary>
    private int RenderedErrorRows => IsExpanded
        ? _errorLines.Length
        : Math.Min(_errorLines.Length, ToolFoldingPolicy.MaxErrorRenderLines);

    /// <summary>错误块折叠提示（折叠态超出 10 行才出 — 基准 plusLines &gt; 0）。</summary>
    private bool ShowsErrorHint => !IsExpanded && _errorLines.Length > ToolFoldingPolicy.MaxErrorRenderLines;

    /// <summary>展开态（Ctrl+O 切换 — Driver 接线；展开时 RawOutput 全量渲染）。</summary>
    public bool IsExpanded { get; private set; }

    /// <summary>设置展开态（Driver/S6 接线 — ctrl+o 消费完整 RawOutput；无折叠数据时展开为无操作高度不变）。</summary>
    public void SetExpanded(bool expanded) => IsExpanded = expanded;

    /// <summary>切换展开态（M8-4 交互统一入口 — 上游消息光标 Enter 展开消费；高度变化由下次 MeasureHeight 反映）。</summary>
    public void ToggleExpand() => SetExpanded(!IsExpanded);

    /// <summary>补丁渲染行数总账（折叠前）。
    /// TASK182 — 只有一个 hunk 时不出 "@@ … @@" 头：claude 的补丁块也没有这一行，而单 hunk 的
    /// 头只说明"从第 1 行开始"，纯占位；多 hunk 保留，用来分隔段落。</summary>
    private int TotalPatchRows => Patch is { } patch
        ? patch.Sum(static hunk => hunk.Lines.Length) + (patch.Length > 1 ? patch.Length : 0)
        : 0;

    /// <summary>补丁渲染行数（折叠态超 10 行上限折叠 — 对齐基准 Write MAX_LINES_TO_RENDER=10 先例；展开态全量）。</summary>
    private int RenderedPatchRows => IsExpanded ? TotalPatchRows : Math.Min(TotalPatchRows, ToolFoldingPolicy.MaxWritePreviewLines);

    /// <summary>补丁折叠提示行（折叠态预览外还有行才出 — 展开态提示行消失）。</summary>
    private bool ShowsPatchHint => !IsExpanded && TotalPatchRows > ToolFoldingPolicy.MaxWritePreviewLines;

    /// <summary>输出可见行数 — 无输出 0；空白输出 1（"(No output)" 占位）；展开态全量；折叠态按 HiddenLines 换算；
    /// 与摘要行重复的首行（TASK107 — 引擎 summary 取自结果文本前 200 字符）不重复渲染。</summary>
    private int VisibleOutputRowCount
    {
        get
        {
            if (RawOutput is null)
            {
                return 0;
            }

            if (_outputLines.Length == 0)
            {
                return 1;
            }

            var visible = IsExpanded
                ? _outputLines.Length
                : ToolFoldingPolicy.VisibleOutputLines(_outputLines.Length, HiddenLines, PreviewLimit);
            return Math.Max(0, visible - DuplicatedOutputRows);
        }
    }

    /// <summary>输出块首部需要跳过的行数（与摘要行文本相同则跳 1 行 — 避免 ⎿ 行与输出块首行重复上屏）。
    /// 摘要被抑制（<see cref="DisplaySummary"/> 空 = 摘要与原始输出前缀重复）时不跳：此时 ⎿ 行消失，
    /// 首输出行必须与 ⎿ 前缀同行，跳过等于丢内容。</summary>
    private int DuplicatedOutputRows =>
        DisplaySummary.Length > 0
        && _summaryLine.Length > 0
        && _outputLines.Length > 0
        && string.Equals(_outputLines[0].TrimEnd('\r', ' '), _summaryLine, StringComparison.Ordinal)
            ? 1
            : 0;

    /// <summary>输出折叠提示行（差 1 行特例不出提示 — terminal.ts L44-54）。</summary>
    private bool ShowsOutputHint =>
        !IsExpanded && RawOutput is not null && _outputLines.Length > 0 && ToolFoldingPolicy.ShowsCollapseHint(HiddenLines);

    /// <summary>内容高度 = margin 1 + （错误块行数 + 折叠提示 | summary 0/1 + patch 预览 + patch 提示 0/1
    /// + 输出行 + 输出提示 0/1）。错误形态单块承载全文，不再叠摘要行与输出预览。</summary>
    public int MeasureHeight(int width) => IsError
        ? 1
            + RenderedErrorRows + (ShowsErrorHint ? 1 : 0)
            + RenderedPatchRows + (ShowsPatchHint ? 1 : 0)
        : 1
            + SummaryRowCount(width)
            + RenderedPatchRows + (ShowsPatchHint ? 1 : 0)
            + VisibleOutputRowCount + (ShowsOutputHint ? 1 : 0);

    /// <summary>鼠标悬停态（hover 命中时在首行叠加下划线提示可点击展开）。</summary>
    public bool IsHovered { get; set; }

    /// <summary>渲染：margin 留空 → 错误块（error 色多行 + 折叠提示）或 summary ⎿ 行 →
    /// patch 预览块 + 折叠提示 → 输出折叠块 + 折叠提示。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var row = IsError
            ? RenderErrorRows(screen, frame, theme, frame.Y + 1)
            : RenderSummaryRow(screen, frame, theme, frame.Y + 1);
        row = RenderPatchRows(screen, frame, theme, row);
        if (IsError)
        {
            if (IsHovered && frame.Y + 1 < screen.Rows)
            {
                ToolCallItem.ApplyRowUnderline(screen, frame.Y + 1, frame.X, frame.Right);
            }

            return;
        }

        RenderOutputRows(screen, frame, theme, row);
        if (IsHovered && frame.Y + 1 < screen.Rows)
        {
            ToolCallItem.ApplyRowUnderline(screen, frame.Y + 1, frame.X, frame.Right);
        }
    }

    /// <summary>错误块渲染 — 每行 error 色（首行 ⎿ 前缀 dim，续行缩进对齐）+ 超限折叠提示。</summary>
    private int RenderErrorRows(Screen screen, Rect frame, Theme theme, int row)
    {
        var rendered = RenderedErrorRows;
        for (var i = 0; i < rendered; i++)
        {
            if (IsExpanded)
            {
                // ctrl+o 展开态 — 错误正文同样套展开块背景
                MessageRenderer.RenderExpandedToolErrorLine(screen, DialogLayout.RowFrame(frame, row), theme, _errorLines[i], i == 0);
            }
            else
            {
                MessageRenderer.RenderToolErrorLine(screen, DialogLayout.RowFrame(frame, row), theme, _errorLines[i], i == 0);
            }
            row++;
        }

        if (ShowsErrorHint)
        {
            MessageRenderer.RenderErrorCollapseHint(screen, DialogLayout.RowFrame(frame, row), theme, _errorLines.Length - rendered);
            row++;
        }

        return row;
    }

    /// <summary>summary 行渲染（空摘要跳过不占行；有 diff 统计时统计行取代引擎摘要；
    /// 多行摘要只渲染首个非空行 — 换行在单次 WriteText 里会被零宽规则吞掉导致整段粘连）。</summary>
    private int RenderSummaryRow(Screen screen, Rect frame, Theme theme, int row)
    {
        if (Stats is { IsEmpty: false } stats)
        {
            MessageRenderer.RenderDiffStats(screen, DialogLayout.RowFrame(frame, row), theme, stats);
            return row + 1;
        }

        if (DisplaySummary.Length == 0)
        {
            return row;
        }

        var lines = SummaryLines(frame.Width);
        for (var i = 0; i < lines.Length; i++)
        {
            MessageRenderer.RenderToolResultLine(screen, DialogLayout.RowFrame(frame, row + i), theme, lines[i], i == 0);
        }

        return row + lines.Length;
    }

    /// <summary>patch 块渲染 — hunk 预览（header dim / 行按 Kind 着色 + gutter 行号 + 语法色段）+ 超限折叠提示。</summary>
    private int RenderPatchRows(Screen screen, Rect frame, Theme theme, int row)
    {
        var renderedRows = RenderedPatchRows;
        if (Patch is not { } patch)
        {
            return row;
        }

        for (var hunkIndex = 0; hunkIndex < patch.Length; hunkIndex++)
        {
            var hunk = patch[hunkIndex];
            if (renderedRows == 0)
            {
                break;
            }

            // TASK182 — 单 hunk 不渲染 "@@" 头（对齐 claude；行数计入 TotalPatchRows）
            if (patch.Length > 1)
            {
                MessageRenderer.RenderDiffHeader(screen, DialogLayout.RowFrame(frame, row), theme, hunk.Header);
                row++;
                renderedRows--;
                if (renderedRows == 0)
                {
                    break;
                }
            }
            for (var lineIndex = 0; lineIndex < hunk.Lines.Length; lineIndex++)
            {
                if (renderedRows == 0)
                {
                    break;
                }

                MessageRenderer.RenderDiffLine(
                    screen,
                    DialogLayout.RowFrame(frame, row),
                    theme,
                    hunk.Lines[lineIndex],
                    _lineNumbers[hunkIndex][lineIndex],
                    _gutterDigits,
                    _syntaxSpans?[hunkIndex]?[lineIndex]);
                row++;
                renderedRows--;
            }
        }

        if (ShowsPatchHint)
        {
            MessageRenderer.RenderDiffCollapseHint(screen, DialogLayout.RowFrame(frame, row), theme, TotalPatchRows - RenderedPatchRows);
            row++;
        }

        return row;
    }

    /// <summary>构造期预高亮（渲染帧拍零高亮成本 — ToolCallItem._displayLines 构造期缓存先例）：
    /// 语言检测（summary 路径扩展名 → DiffGutter.DetectLanguage）+ 逐 hunk new 侧行会话高亮；
    /// 无高亮器 / 无语言 / 空 patch → null 全降级纯 diff 色（高亮失败不阻塞渲染）。</summary>
    private static IReadOnlyList<HighlightSpan>?[][]? HighlightPatchLines(DiffHunk[]? patch, ICodeHighlighter? highlighter, string summary)
    {
        if (patch is not { Length: > 0 } || highlighter is null || DiffGutter.DetectLanguage(summary) is not { } language)
        {
            return null;
        }

        return patch.Select(hunk => DiffGutter.HighlightHunkLines(hunk, highlighter, language)).ToArray();
    }

    /// <summary>输出块渲染 — 空白输出 "(No output)" dim；折叠首行（空 summary 时与 ⎿ 同行）/ 续行 5 列缩进 + 折叠提示。</summary>
    private int RenderOutputRows(Screen screen, Rect frame, Theme theme, int row)
    {
        if (RawOutput is null)
        {
            return row;
        }

        if (_outputLines.Length == 0)
        {
            MessageRenderer.RenderNoOutput(screen, DialogLayout.RowFrame(frame, row), theme);
            return row + 1;
        }

        var start = DuplicatedOutputRows;
        var visible = VisibleOutputRowCount;
        for (var offset = 0; offset < visible; offset++)
        {
            var i = start + offset;
            // TASK181 D5 — 注入行弱化（引擎写给模型的说明，不是结果本身）
            var dim = i < _injectedRows.Length && _injectedRows[i];
            if (offset == 0 && start == 0 && DisplaySummary.Length == 0)
            {
                if (IsExpanded)
                {
                    MessageRenderer.RenderExpandedToolResult(screen, DialogLayout.RowFrame(frame, row), theme, _outputLines[0].TrimEnd('\r'));
                }
                else
                {
                    MessageRenderer.RenderToolResult(screen, DialogLayout.RowFrame(frame, row), theme, _outputLines[0].TrimEnd('\r'));
                }
            }
            else if (IsExpanded)
            {
                // ctrl+o 展开态 — 满行展开块背景，与折叠态的零背景形成视觉区分（"分不清"修复）
                MessageRenderer.RenderExpandedToolOutputLine(screen, DialogLayout.RowFrame(frame, row), theme, _outputLines[i], dim);
            }
            else
            {
                MessageRenderer.RenderToolOutputLine(screen, DialogLayout.RowFrame(frame, row), theme, _outputLines[i], dim);
            }

            row++;
        }

        if (ShowsOutputHint)
        {
            MessageRenderer.RenderToolOutputHint(screen, DialogLayout.RowFrame(frame, row), theme, HiddenLines);
            row++;
        }

        return row;
    }

    /// <summary>拆分错误块行 — 已归一文本按 \n 切分（空内容保留裸前缀单行 — 基准同形）。</summary>
    private static string[] SplitErrorLines(string normalized) =>
        MessageRenderer.ExpandTabs(normalized).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    /// <summary>取首个非空行（TASK107 — 摘要渲染行；全空白返回空串）。
    /// 摘要语义是「结果首行」，多行 resultText 直接写屏会因 \n 零宽被跳过而整段粘连。</summary>
    private static string FirstNonEmptyLine(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0)
            {
                return line;
            }
        }

        return string.Empty;
    }

    /// <summary>拆分输出行 — null 空数组；制表符先按 4 空格展开（'\t' 写屏零宽会被吞，缩进整段丢失）；
    /// 尾部空白修剪（基准 renderTruncatedContent trimEnd）后空为无输出占位；\r 行尾清理。</summary>
    private static string[] SplitRawOutput(string? rawOutput)
    {
        if (rawOutput is null)
        {
            return [];
        }

        var trimmed = MessageRenderer.ExpandTabs(rawOutput).TrimEnd();
        return trimmed.Length == 0 ? [] : trimmed.Split('\n');
    }

    /// <summary>单行 frame（Y 为该渲染行，高度 1）。</summary>

    /// <summary>首行文本 + diff 行内容匹配（transcript 搜索）；错误形态按错误块全文匹配。</summary>
    public bool ContainsText(string query) =>
        DisplaySummary.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Summary.Contains(query, StringComparison.OrdinalIgnoreCase)
        || (IsError && ErrorText.Contains(query, StringComparison.OrdinalIgnoreCase))
        || (Patch?.Any(hunk => hunk.Lines.Any(line => line.Content.Contains(query, StringComparison.OrdinalIgnoreCase))) ?? false);
}

/// <summary>
/// 带补丁的工具结果项（M7-2 StructuredDiff）— 薄委托 ToolResultItem（summary + patch 契约子集，
/// 渲染/测量逻辑唯一来源 = core；既有 Driver 构造签名兼容）。patch 全量渲染
/// （基准 update 渲染完整 diff 不截断 — FileWriteTool/UI.tsx "update renders the full diff"），
/// 仅超 10 行预览上限折叠为 "… +N lines (Ctrl+O)" dim（上限对齐基准 Write MAX_LINES_TO_RENDER=10 防刷屏先例）。
/// codeHighlighter（TASK066 F1 — 可选尾参默认 null 零破坏）：透传 core 驱动 gutter 行号 +
/// 行级语法高亮增强；null = 纯 diff 色降级现形态。
/// </summary>
public sealed class DiffResultItem(string summary, DiffHunk[] patch, ICodeHighlighter? codeHighlighter = null) : IScrollItem, ICursorNavigable, ITextMatchable
{
    /// <summary>渲染/测量核心（统一契约构造 — 无 RawOutput 的纯 patch 形态 + 高亮器透传）。</summary>
    private readonly ToolResultItem _core = new(summary, patch, null, 0, codeHighlighter: codeHighlighter);

    /// <summary>工具结果摘要（引擎原文 — 首行实际文案见 DisplaySummary）。</summary>
    public string Summary => summary;

    /// <summary>首行实际文案（TASK069-M3 — 有 patch 时是 `Added N lines, removed M lines`）。</summary>
    public string DisplaySummary => _core.DisplaySummary;

    /// <summary>结构化补丁 hunks（驱动侧断言与渲染共享）。</summary>
    public DiffHunk[] Patch => patch;

    /// <summary>内容高度委托 core（margin 1 + summary 1 + 预览行数 + 折叠提示）。</summary>
    public int MeasureHeight(int width) => _core.MeasureHeight(width);

    /// <summary>渲染委托 core（summary ⎿ 行 → hunk 预览 → 折叠提示）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme) => _core.Render(screen, frame, theme);

    /// <summary>展开态委托 core（M8-4 展开交互 — 上游消息光标 Enter 消费面）。</summary>
    public bool IsExpanded => _core.IsExpanded;

    /// <summary>切换展开态委托 core（高度变化由下次 MeasureHeight 反映）。</summary>
    public void ToggleExpand() => _core.ToggleExpand();

    /// <summary>摘要 + diff 行内容匹配（委托 core — transcript 搜索）。</summary>
    public bool ContainsText(string query) => _core.ContainsText(query);
}

/// <summary>错误消息项（● theme.Error 红色 + 正文，bridge error 事件载体）。
/// TASK069-E4 — 正文超 <see cref="ToolFoldingPolicy.MaxApiErrorChars"/> 时截断并追加 dim
/// `(ctrl+o 展开)` 引导（ctrl+o 进 transcript 看全文，对齐基准 MAX_API_ERROR_CHARS 语义）；
/// 含换行时逐行渲染（续行 2 列缩进）— 此前 '\n' 被 WriteText 零宽规则吞掉挤成一行。
/// TASK211 — 正文按帧宽折行（此前只按 '\n' 拆，长错文被 frame.Right 硬裁：Hub 400 的
/// 「检查网络与凭据是否有效，或运行 /login 重新登录后再试」在 120 列里只剩「检查网络与」，
/// 可操作建议恰好被裁掉）。折行宽度 = 内容宽 - <see cref="MessageRenderer.ErrorBodyIndent"/>。</summary>
public sealed class ErrorMessageItem(string text) : IScrollItem, ICursorNavigable, ITextMatchable
{
    /// <summary>待折行正文（截断 + 制表符展开 + CRLF 归一一次算好）。</summary>
    private readonly string _body = MessageRenderer.ExpandTabs(Truncate(text)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>折行结果缓存（按内容宽度；渲染帧拍与 MeasureHeight 共用，保证行数一致）。</summary>
    private string[]? _lines;

    /// <summary>缓存对应宽度（-1 = 未计算）。</summary>
    private int _linesWidth = -1;

    /// <summary>错误正文全文（搜索/transcript 投影用 — 渲染按行截断）。</summary>
    public string Text { get; } = text;

    /// <summary>是否已截断（渲染展开引导依据）。</summary>
    public bool IsTruncated => Text.Length > ToolFoldingPolicy.MaxApiErrorChars;

    /// <summary>内容高度 = margin 1 + 折行后正文行数 + 截断引导 0/1。</summary>
    public int MeasureHeight(int width) => 1 + Lines(width).Length + (IsTruncated ? 1 : 0);

    /// <summary>margin 行留空，正文从 frame.Y+1 起逐行渲染，截断时末行加 dim 引导。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var row = frame.Y + 1;
        foreach (var line in Lines(frame.Width))
        {
            MessageRenderer.RenderErrorLine(screen, frame with { Y = row, Height = 1 }, theme, line, row == frame.Y + 1);
            row++;
        }

        if (IsTruncated)
        {
            MessageRenderer.RenderErrorExpandHint(screen, frame with { Y = row, Height = 1 }, theme);
        }
    }

    /// <summary>错误正文匹配（全文 — 截断不影响搜索）。</summary>
    public bool ContainsText(string query) => Text.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>按内容宽度折行（同宽度复用缓存 — MeasureHeight 与 Render 必须同行数）。</summary>
    private string[] Lines(int width)
    {
        if (_lines is not null && _linesWidth == width)
        {
            return _lines;
        }

        _linesWidth = width;
        _lines = PermissionTextWrap.Wrap(_body, Math.Max(1, width - MessageRenderer.ErrorBodyIndent));
        return _lines;
    }

    /// <summary>按字符上限截断（超限加省略号 — 对齐基准 `slice(0, MAX) + "…"`）。</summary>
    private static string Truncate(string text) =>
        text.Length > ToolFoldingPolicy.MaxApiErrorChars
            ? string.Concat(text.AsSpan(0, ToolFoldingPolicy.MaxApiErrorChars), "…")
            : text;
}

/// <summary>系统旁白行项（TASK130-A5 — hook <c>systemMessage</c> 等「只上屏」提示）：
/// dim 整行、无 margin、不参与消息光标导航（旁白非对话内容），也不并入助手正文。</summary>
public sealed class SystemNoticeItem(string text) : IScrollItem, ITextMatchable
{
    /// <summary>旁白全文。</summary>
    public string Text { get; } = text;

    /// <summary>单行高度。</summary>
    public int MeasureHeight(int width) => 1;

    /// <summary>dim 样式渲染整行。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        screen.WriteText(frame.Y, frame.X, Text, dim, frame.Right);
    }

    /// <summary>旁白匹配（transcript 搜索用）。</summary>
    public bool ContainsText(string query) => Text.Contains(query, StringComparison.OrdinalIgnoreCase);
}

/// <summary>启动行语义（TASK108 P12 — 状态与诊断分色：正常启动进度不该画成错误红）。</summary>
public enum StartupLineKind
{
    /// <summary>启动进度（`引擎启动中…`）— dim 弱化，首拍 session_info 后撤除。</summary>
    Status,

    /// <summary>诊断信息（`[diag] …`，仅 JCC_DEBUGLOG=1）— Warning 黄，与正常状态区分。</summary>
    Diagnostic,
}

/// <summary>启动行项 — 纳入 TUI 渲染内容使应用内选区覆盖（无需 Shift 选择）。
/// 按 <see cref="StartupLineKind"/> 分色：Status dim / Diagnostic Warning。
/// TASK417 — 按显示列宽折行：WT 120 列首屏上配置摘要/诊断行曾被右缘硬裁（`/config check` 被切半），
/// 折行后长行完整可达（MeasureHeight 与 Render 共用 <see cref="PermissionTextWrap.Wrap"/> 同源行集）。</summary>
public sealed class StartupLineItem(string text, StartupLineKind kind = StartupLineKind.Status) : IScrollItem
{
    /// <summary>启动行文本。</summary>
    public string Text { get; } = text;

    /// <summary>行语义（决定配色）。</summary>
    public StartupLineKind Kind { get; } = kind;

    /// <summary>折行高度（至少 1 行 — 空文本也占位保持旧布局）。</summary>
    public int MeasureHeight(int width) => Math.Max(1, WrapLines(width).Length);

    /// <summary>按语义分色渲染折行后的各行（Status=dim，Diagnostic=Warning）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme)
    {
        var style = Kind == StartupLineKind.Diagnostic
            ? screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Warning })
            : screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var lines = WrapLines(frame.Width);
        for (var i = 0; i < lines.Length && i < frame.Height; i++)
        {
            screen.WriteText(frame.Y + i, frame.X, lines[i], style, frame.Right);
        }
    }

    /// <summary>折行行集（显式换行拆段 + 按显示列宽 word-wrap；宽度未知/≤0 时原样单行）。</summary>
    private string[] WrapLines(int width) =>
        string.IsNullOrEmpty(Text) ? [] : PermissionTextWrap.Wrap(Text, width);
}
