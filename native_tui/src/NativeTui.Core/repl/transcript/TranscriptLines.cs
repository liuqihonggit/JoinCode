namespace NativeTui.Core.Repl;

/// <summary>
/// transcript 快照行投影器（S6 收敛 — TranscriptController 快照提供器的数据面）：
/// 消息滚动项 → 全文行序列（verbose 形态 — CoT 全文 / 工具输出全量 / Markdown 块展开，
/// 对齐基准 transcript verbose 渲染）。行前缀对齐主屏渲染形态（❯ 用户 / ● 消息 / ⎿ 结果缩进 /
/// ∴ CoT）供 transcript 全屏阅读定位。
/// TASK175 — 每行同时带 <see cref="TranscriptLineKind"/>：详情页此前是"整屏同色白纸"，
/// 用户读不出工具结果与正文的边界；有了种类，<see cref="TranscriptRenderer"/> 才能按内容分区着色
/// （用户块 / 工具结果块 / 错误块 / diff 红绿 / CoT 弱化），与主屏视觉语言一致。
/// CoT 行数守卫 200（对齐 AssistantMessageItem.MaxThinkingLines — 刷屏防护）。
/// 装饰项（banner/spinner/对话框/分隔线）投影为空（transcript 只看消息流）。
/// </summary>
public static class TranscriptLines
{
    /// <summary>CoT 全文行数上限守卫（对齐消息项截断先例 — CoT 刷屏防护）。</summary>
    private static readonly int MaxThinkingLines = TuiParams.GetInt("TranscriptLines.MaxThinkingLines"); // yaml默认 200

    /// <summary>工具结果缩进前缀（对齐 MessageRenderer 渲染形态 — transcript 行可读定位）。</summary>
    private const string ToolResultIndent = Figures.ToolResultIndent;

    /// <summary>流式正文续行缩进（对齐 StreamingTextItem 渲染形态）。</summary>
    private const string StreamingContinuation = "      ";

    /// <summary>投影消息项的全文行（纯文本外壳 — 搜索/导出/旧调用方兼容；种类见 <see cref="ProjectLines"/>）。</summary>
    public static IEnumerable<string> Project(IScrollItem item) =>
        ProjectLines(item).Select(static line => line.Text);

    /// <summary>投影消息项的全文行（带种类 — 空序列 = 装饰项跳过）。</summary>
    public static IEnumerable<TranscriptLine> ProjectLines(IScrollItem item)
    {
        return item switch
        {
            UserMessageItem user => WithKind(PrefixedLines($"{Figures.Pointer} ", user.Text), TranscriptLineKind.User),
            AssistantMessageItem assistant => ThinkingLinesFor(assistant.ThinkingRedacted, assistant.ThinkingContent)
                .Concat(WithKind(PrefixedLines($"{Figures.MessageBullet} ", assistant.Text), TranscriptLineKind.Assistant)),
            MarkdownMessageItem markdown => ThinkingLinesFor(markdown.ThinkingRedacted, markdown.ThinkingContent)
                .Concat(WithKind(MarkdownLines(markdown.Document), TranscriptLineKind.Assistant)),
            ToolCallItem toolCall => WithKind(ToolCallLines(toolCall), TranscriptLineKind.ToolCall),
            ToolResultItem result => ToolResultLines(result),
            DiffResultItem diff => DiffLines(diff),
            ErrorMessageItem error => WithKind(PrefixedLines($"{Figures.MessageBullet} ", error.Text), TranscriptLineKind.ToolError),
            StreamingTextItem streaming => WithKind(IndentedLines(streaming.Text), TranscriptLineKind.Assistant),
            SubagentGroupItem group => WithKind(SubagentLines(group), TranscriptLineKind.Meta),
            CollapsedToolGroupItem collapsed => WithKind(CollapsedGroupLines(collapsed), TranscriptLineKind.Meta),
            CondensedToolProgressItem condensed => WithKind(CondensedLines(condensed), TranscriptLineKind.Meta),
            // TASK145 — 每轮注入折叠项：展开态投影 header 行 + 正文 rail 缩进层次，塌缩态投影 rail 摘要行。
            // TASK107 P10 — Summary 不带前缀，投影层统一补 rail；折叠态不得重复前缀。
            PromptContextItem prompt => prompt.Expanded
                ? PromptExpandedLines(prompt)
                : [new TranscriptLine($"{Figures.BlockquoteBar} {prompt.Summary}", TranscriptLineKind.Prompt)],
            _ => [],
        };
    }

    /// <summary>给纯文本行统一挂种类（投影内部唯一入口 — 保证种类与文本同源成型）。</summary>
    private static IEnumerable<TranscriptLine> WithKind(IEnumerable<string> lines, TranscriptLineKind kind) =>
        lines.Select(line => new TranscriptLine(line, kind));

    /// <summary>
    /// 按显示宽度折行（TASK106 真机缺陷 — transcript 页是绝对定位写入，右缘即裁，没有终端软折行：
    /// 长段落必须自己折，否则详情页整段被切在右边界，读不到句尾）。
    /// 宽度按 <see cref="RuneWidth"/> 计（CJK 双宽）；ASCII 尽量在空白处断（回落硬断）；
    /// 折出的小段不带前导空白（空白不落行首）。width &lt;= 0 或本行不超宽时原样返回。
    /// TASK181 — 制表符先按 4 空格展开：详情页是逐格绝对定位写屏，'\t' 零宽会被跳过，
    /// 真机表现为工具输出行号与内容粘成 `1TODO: …`（主屏有 ExpandTabs，详情页这条链路漏了）。
    /// 折行是所有详情页行的必经漏斗（进入建快照 + Rewrap 都走这里），在此展开可覆盖全部分支。
    /// </summary>
    public static IEnumerable<string> Wrap(string line, int width) => Wrap(line, width, string.Empty);

    /// <summary>按行种类折行（TASK426 — 每轮注入的 rail 前缀在续行保持悬挂缩进，窄屏折行后仍对齐到 rail 右侧）。</summary>
    public static IEnumerable<string> Wrap(string line, int width, TranscriptLineKind kind) =>
        Wrap(line, width, kind == TranscriptLineKind.Prompt ? PromptHangingPrefix(line) : string.Empty);

    /// <summary>每轮注入行的续行悬挂前缀：正文行（"  ▎ "）→ 4 空格，header 行（"▎ "）→ 2 空格，其余原样。</summary>
    public static string PromptHangingPrefix(string line)
    {
        var bodyPrefix = $"  {Figures.BlockquoteBar} ";
        if (line.StartsWith(bodyPrefix, StringComparison.Ordinal))
        {
            return new string(' ', RuneWidth.OfText(bodyPrefix));
        }

        var headerPrefix = $"{Figures.BlockquoteBar} ";
        if (line.StartsWith(headerPrefix, StringComparison.Ordinal))
        {
            return new string(' ', RuneWidth.OfText(headerPrefix));
        }

        return string.Empty;
    }

    /// <summary>按显示宽度折行（带续行悬挂前缀；前缀计入续行宽度）。</summary>
    public static IEnumerable<string> Wrap(string line, int width, string continuationPrefix)
    {
        line = ExpandTabs(line);
        if (width <= 0 || RuneWidth.OfText(line) <= width)
        {
            return [line];
        }

        var prefixWidth = RuneWidth.OfText(continuationPrefix);
        var result = new List<string>();
        var start = 0;
        var currentPrefix = string.Empty;
        while (start < line.Length)
        {
            var available = width - RuneWidth.OfText(currentPrefix);
            var used = 0;
            var cursor = start;
            var lastBreak = -1;
            var previousWasWordChar = false;
            while (cursor < line.Length)
            {
                var ch = line[cursor];
                var charLength = 1;
                int runeWidth;
                bool isWordChar;
                if (ch < 0x80)
                {
                    runeWidth = ch >= 0x20 || ch == '\0' ? 1 : 0;
                    isWordChar = IsAsciiWordChar(ch);
                }
                else
                {
                    var rune = RuneWidth.DecodeRune(line.AsSpan(), cursor, out charLength);
                    runeWidth = RuneWidth.Of(rune);
                    isWordChar = IsWordChar(rune);
                }

                if (cursor > start && !(previousWasWordChar && isWordChar))
                {
                    lastBreak = cursor;
                }

                if (used + runeWidth > available)
                {
                    break;
                }

                used += runeWidth;
                previousWasWordChar = isWordChar;
                cursor += charLength;
            }

            if (cursor >= line.Length)
            {
                result.Add(currentPrefix + line[start..].TrimEnd());
                break;
            }

            // 优先在分词边界断（英文单词不被腰斩）；整段无边界（超长 token）才硬断
            var end = lastBreak > start ? lastBreak : cursor;
            if (end <= start)
            {
                // 首 rune 宽于可用列宽：至少推进一个 rune，避免原地打转
                RuneWidth.DecodeRune(line.AsSpan(), start, out var firstLength);
                end = start + firstLength;
            }

            result.Add(currentPrefix + line[start..end].TrimEnd());
            start = end;
            while (start < line.Length && line[start] == ' ')
            {
                start++;
            }

            currentPrefix = prefixWidth > 0 && available - prefixWidth > 0 ? continuationPrefix : string.Empty;
        }

        return result;
    }

    /// <summary>制表符 → 4 空格（与 <see cref="MessageRenderer.ExpandTabs"/> 同一口径 — 主屏/详情页缩进量必须一致）。</summary>
    private static string ExpandTabs(string line) =>
        line.IndexOf('\t') < 0 ? line : line.Replace("\t", "    ", StringComparison.Ordinal);

    /// <summary>ASCII 字符是否词内字符（字母/数字/下划线/连字符）。</summary>
    private static bool IsAsciiWordChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '_' or '-';

    /// <summary>rune 是否词内字符（仅 ASCII 字母数字与 _ - 视为词内，CJK/空白/标点天然是断点）。</summary>
    private static bool IsWordChar(Rune rune) =>
        rune.Value < 128 && IsAsciiWordChar((char)rune.Value);

    /// <summary>带前缀的文本行（\n 分行 — 首行带前缀，续行原样）。</summary>
    private static IEnumerable<string> PrefixedLines(string prefix, string text)
    {
        if (text.Length == 0)
        {
            yield return prefix.TrimEnd();
            yield break;
        }

        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            yield return i == 0 ? prefix + lines[i] : lines[i];
        }
    }

    /// <summary>展开态投影：header 行（轮次/字符/工具 + 回填 tokens）+ 正文 rail 缩进层次（空行保留裸行）。</summary>
    private static IEnumerable<TranscriptLine> PromptExpandedLines(PromptContextItem prompt)
    {
        var tokenNote = prompt.PromptTokens is { } tokens
            ? $"{Figures.MiddotSeparator}约 {tokens} tokens"
            : string.Empty;
        yield return new TranscriptLine($"{Figures.BlockquoteBar} {prompt.Summary}{tokenNote}", TranscriptLineKind.Prompt);

        var bodyPrefix = $"  {Figures.BlockquoteBar} ";
        foreach (var bodyLine in prompt.ExpandedContent.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            yield return new TranscriptLine(bodyLine.Length == 0 ? string.Empty : $"{bodyPrefix}{bodyLine}", TranscriptLineKind.Prompt);
        }
    }

    /// <summary>TASK069 #18 — 思考行投影：脱敏块无 CoT 文本，投影 "✻ Thinking…" 存根
    ///（对齐基准 AssistantRedactedThinkingMessage — transcript/verbose 才可见）。</summary>
    private static IEnumerable<TranscriptLine> ThinkingLinesFor(bool redacted, string? thinkingContent) =>
        redacted
            ? [new TranscriptLine($"{Figures.TeardropAsterisk} Thinking…", TranscriptLineKind.Thinking)]
            : ThinkingLines(thinkingContent);

    /// <summary>CoT 全文行（截断守卫 — 超限截断附提示行；null/空 = 空）。</summary>
    private static IEnumerable<TranscriptLine> ThinkingLines(string? thinkingContent)
    {
        if (thinkingContent is not { Length: > 0 })
        {
            return [];
        }

        var lines = thinkingContent.Split('\n');
        var capped = lines.Length > MaxThinkingLines
            ? lines[..MaxThinkingLines].Append($"… 思考内容超 {MaxThinkingLines} 行已截断")
            : lines;
        // TASK107 — 每行加 ∴ 前缀：详情页里 CoT 与正文同为裸文本，无前缀时读不出边界
        return capped.Select(line => new TranscriptLine($"{Figures.ThereforeSign} {line}", TranscriptLineKind.Thinking));
    }

    /// <summary>Markdown 块模型 → 行（块间空行 — 阅读形态还原）。
    /// TASK107 P7/P8 — 详情页曾自带一套"块拍平"投影（表格按 `a | b` 源形态、嵌套列表拼进父项、
    /// 分隔行 `|---|---|` 直接上屏），与主屏 box 边框/缩进形态不一致。改为复用
    /// <see cref="MarkdownLayout"/>（主屏同一套布局器），保证两处渲染同源；
    /// 宽度取无界值：折行交给 <see cref="Wrap"/>（详情页有真实宽度时统一折）。</summary>
    private static IEnumerable<string> MarkdownLines(MarkdownDocument document)
    {
        var blocks = MarkdownLayout.Layout(document, UnboundedLayoutWidth)
            .Select(static segments => string.Concat(segments.Select(static segment => segment.Text)))
            .Where(static line => line.Length > 0)
            .ToList();
        // 圆点行占位（对齐主屏 ● col0 形态 — 空文档也保底 1 行）
        var firstLine = blocks.Count > 0 ? blocks[0] : string.Empty;
        yield return $"{Figures.MessageBullet} {firstLine}";
        foreach (var line in blocks.Skip(1))
        {
            yield return line;
        }
    }

    /// <summary>详情页布局宽度（无界 — 段落不在布局层折行，折行由 <see cref="Wrap"/> 按真实宽度统一处理）。</summary>
    private const int UnboundedLayoutWidth = int.MaxValue;

    /// <summary>工具调用行 — `● Name(args)` 标题行 + 参数续行（对齐主屏
    /// <see cref="MessageRenderer.RenderToolCall"/> 形态：单行闭括号、多行末行闭括号）。
    /// TASK107 P11 — 详情页曾省略包裹括号（"● Bash echo hi"），与主屏 "● Bash(echo hi)" 不一致。</summary>
    private static IEnumerable<string> ToolCallLines(ToolCallItem toolCall)
    {
        var lines = toolCall.DisplayArgs.Split('\n');
        var first = lines[0].TrimEnd('\r');
        yield return lines.Length == 1
            ? $"{Figures.MessageBullet} {toolCall.DisplayToolName}({first})"
            : $"{Figures.MessageBullet} {toolCall.DisplayToolName}({first}";
        for (var i = 1; i < lines.Length; i++)
        {
            var text = lines[i].TrimEnd('\r');
            yield return i == lines.Length - 1 ? $"  {text})" : $"  {text}";
        }
    }

    /// <summary>工具结果行（verbose 全量）— summary ⎿ 行 + patch hunks + RawOutput 全行；
    /// 错误形态（TASK069-M5）投影归一后的错误块全文（与渲染同源，不叠摘要 + 输出两份）。</summary>
    private static IEnumerable<TranscriptLine> ToolResultLines(ToolResultItem result)
    {
        if (result.IsError)
        {
            foreach (var line in WithKind(ErrorBlockLines(result.ErrorText), TranscriptLineKind.ToolError))
            {
                yield return line;
            }

            foreach (var line in PatchLines(result.Patch))
            {
                yield return line;
            }

            yield break;
        }

        // TASK107 — 摘要取首个非空行（多行 resultText 直接拼 "\n" 会在详情页挤成一行；
        // 全文由下方 RawOutput 承载，摘要只做定位锚）。diff 统计行优先（与主屏一致）。
        var summaryLine = result.Stats is { IsEmpty: false } ? result.DisplaySummary : result.SummaryLine;
        if (summaryLine.Length > 0)
        {
            yield return new TranscriptLine($"{ToolResultIndent}{summaryLine}", TranscriptLineKind.ToolResult);
        }

        foreach (var line in PatchLines(result.Patch))
        {
            yield return line;
        }

        if (result.RawOutput is { Length: > 0 } rawOutput)
        {
            var output = rawOutput.TrimEnd();
            // TASK107 — 输出首行与摘要行同源（引擎 summary = 结果文本前 200 字符），
            // 详情页再画一次就是同一句连续出现两遍；首行已由摘要行承载，此处跳过。
            var newlineIndex = output.IndexOf('\n', StringComparison.Ordinal);
            if (summaryLine.Length > 0
                && newlineIndex > 0
                && output[..newlineIndex].TrimEnd(' ', '\r').Equals(summaryLine, StringComparison.Ordinal))
            {
                output = output[(newlineIndex + 1)..];
            }

            // TASK107 P9 — 摘要行已带 "  ⎿  " 前缀；输出块此时整体作为续行缩进，
            // 否则详情页出现连续两行 "⎿"（摘要 + 输出首行各一次，读起来像两条结果）。
            // TASK181 D5 — 输出块里的引擎注入段单独切出来（弱化 + 边界标注），
            // 不再和文件内容铺在同一块底色里。
            foreach (var line in OutputBlockLines(output, firstWithPrefix: summaryLine.Length == 0))
            {
                yield return line;
            }
        }
    }

    /// <summary>
    /// 输出块投影 — 注入段与非注入段分开成型（TASK181 D5）。
    /// <para>非注入段走原来的缩进形态（零回归）；注入段先出一行边界标注
    /// （"… 引擎注入提示 N 行（给模型的说明，非文件内容）"），正文按
    /// <see cref="TranscriptLineKind.Injection"/> 弱化 —— 保真不删字，但不再冒充文件内容。</para>
    /// </summary>
    private static IEnumerable<TranscriptLine> OutputBlockLines(string output, bool firstWithPrefix)
    {
        if (!EngineInjection.Contains(output))
        {
            foreach (var line in WithKind(IndentedLines(output, firstWithPrefix), TranscriptLineKind.ToolResult))
            {
                yield return line;
            }

            yield break;
        }

        var lines = output.Split('\n');
        var marks = EngineInjection.MarkLines(lines);
        var emittedAny = false;
        var i = 0;
        while (i < lines.Length)
        {
            if (!marks[i])
            {
                var start = i;
                while (i < lines.Length && !marks[i])
                {
                    i++;
                }

                for (var k = start; k < i; k++)
                {
                    var prefix = !emittedAny && firstWithPrefix ? ToolResultIndent : StreamingContinuation;
                    emittedAny = true;
                    yield return new TranscriptLine($"{prefix}{lines[k]}", TranscriptLineKind.ToolResult);
                }

                continue;
            }

            var blockStart = i;
            while (i < lines.Length && marks[i])
            {
                i++;
            }

            var body = EngineInjection.BodyLines(lines[blockStart..i]);
            var meaningful = body.Count(static line => line.Trim().Length > 0);
            if (meaningful == 0)
            {
                continue;
            }

            emittedAny = true;
            yield return new TranscriptLine(
                $"{ToolResultIndent}{EngineInjection.MarkerText(meaningful)}", TranscriptLineKind.Injection);
            foreach (var line in body)
            {
                yield return new TranscriptLine($"{StreamingContinuation}{line}", TranscriptLineKind.Injection);
            }
        }
    }

    /// <summary>错误块行（首行 ⎿ 前缀，续行等宽缩进 — 对齐 MessageRenderer.RenderToolErrorLine）。</summary>
    private static IEnumerable<string> ErrorBlockLines(string content)
    {
        var continuation = new string(' ', ToolResultIndent.Length);
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            yield return i == 0 ? $"{ToolResultIndent}{lines[i]}" : $"{continuation}{lines[i]}";
        }
    }

    /// <summary>diff 结果行 — 首行（有 patch 时为增删统计）+ patch hunks（无输出块形态）。</summary>
    private static IEnumerable<TranscriptLine> DiffLines(DiffResultItem diff)
    {
        yield return new TranscriptLine($"{ToolResultIndent}{diff.DisplaySummary}", TranscriptLineKind.ToolResult);
        foreach (var line in PatchLines(diff.Patch))
        {
            yield return line;
        }
    }

    /// <summary>patch hunks → 行（4 缩进 hunk 头 + 行号 gutter + 标记 + 正文 — 与主屏
    /// <see cref="MessageRenderer.RenderDiffLine"/> 同源列格式；TASK108 P16 — 此前详情页只有
    /// +/- 前缀没有行号，改文件后无法按行定位）。新增/删除行带 diff 种类（详情页红绿底色）。</summary>
    private static IEnumerable<TranscriptLine> PatchLines(DiffHunk[]? patch)
    {
        var hunks = patch ?? [];
        var gutterDigits = hunks.Length > 0 ? DiffGutter.GutterDigits(hunks) : 0;
        foreach (var hunk in hunks)
        {
            // TASK182 — 与主屏同规则：只有一个 hunk 时不出 "@@" 头（claude 的补丁块也没有这一行，
            // 单 hunk 的头只说明"从第 1 行开始"，纯占位）；多 hunk 保留，用来分隔段落。
            if (hunks.Length > 1)
            {
                yield return new TranscriptLine($"    {hunk.Header}", TranscriptLineKind.DiffContext);
            }
            var lineNumbers = DiffGutter.AssignLineNumbers(hunk);
            for (var index = 0; index < hunk.Lines.Length; index++)
            {
                var line = hunk.Lines[index];
                var marker = line.Kind switch
                {
                    DiffLineKind.Added => "+",
                    DiffLineKind.Removed => "-",
                    _ => " ",
                };
                var kind = line.Kind switch
                {
                    DiffLineKind.Added => TranscriptLineKind.DiffAdded,
                    DiffLineKind.Removed => TranscriptLineKind.DiffRemoved,
                    _ => TranscriptLineKind.DiffContext,
                };
                var gutter = MessageRenderer.GutterText(lineNumbers[index], gutterDigits);
                yield return new TranscriptLine($"    {gutter}{marker}{line.Content}", kind);
            }
        }
    }

    /// <summary>流式/输出正文行 — 首行 ⎿ 前缀 + 续行缩进（对齐 StreamingTextItem 形态）。
    /// firstWithPrefix = false 时首行也走续行缩进（上层已画过 ⎿ 摘要行）。</summary>
    private static IEnumerable<string> IndentedLines(string text, bool firstWithPrefix = true)
    {
        if (text.Length == 0)
        {
            yield break;
        }

        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            yield return i == 0 && firstWithPrefix
                ? $"{ToolResultIndent}{lines[i]}"
                : $"{StreamingContinuation}{lines[i]}";
        }
    }

    /// <summary>子代理分组行（verbose 全量）— 组头 + 逐条目状态行 + 活动日志行。</summary>
    private static IEnumerable<string> SubagentLines(SubagentGroupItem group)
    {
        yield return $"{Figures.MessageBullet} {group.Coordinator.HeaderText}";
        foreach (var agent in group.Coordinator.Agents)
        {
            yield return $"{ToolResultIndent}{agent.AgentType}（{agent.Description}）· {agent.ToolUseCount} tool uses · {agent.TokenCount} tokens";
            foreach (var activity in agent.RecentActivities)
            {
                yield return $"{StreamingContinuation}{activity.ToolName}: {activity.Summary}";
            }
        }
    }

    /// <summary>聚合组行 — 摘要行 + hint 行（活动态时）。</summary>
    private static IEnumerable<string> CollapsedGroupLines(CollapsedToolGroupItem collapsed)
    {
        yield return $"{Figures.MessageBullet} {collapsed.Aggregator.SummaryText}";
        if (collapsed.Aggregator.HintText is { Length: > 0 } hint && collapsed.IsActive)
        {
            yield return $"{ToolResultIndent}{hint}";
        }
    }

    /// <summary>塌缩进度行（对齐 MessageRenderer.RenderCondensedToolProgress 文案）。</summary>
    private static IEnumerable<string> CondensedLines(CondensedToolProgressItem condensed) =>
        [$"{ToolResultIndent}In progress… · {condensed.ToolUses} tool uses"];
}
