namespace NativeTui.Core.Repl;

/// <summary>
/// 引擎注入块识别（TASK181 D5）：工具结果里由引擎自己 <c>Append</c> 的
/// <c>&lt;system-reminder&gt;…&lt;/system-reminder&gt;</c> 段 —— 它是**给模型看的**，
/// 不是文件/命令的真实输出（`FileToolHandlers.MalwareReminder`、`MemoryFreshnessNote`、
/// `OutputInterventionPrompts` 都是这个形态）。
///
/// <para>显示层的错误在于"不区分"：详情页把这段和文件内容铺在同一块青绿底色里，
/// 读者会以为文件里就写着这段话（TASK179 §7.3）。claude code 不显示这段。</para>
///
/// <para>这里只做**分类**，不做删除：喂给模型的文本一个字不动（保真），
/// 显示层据此把注入行换成弱化样式并加一行边界标注 —— 既不误导，也不丢信息。</para>
/// </summary>
public static class EngineInjection
{
    /// <summary>注入块开始标签（引擎侧固定形态，见 <c>MemoryFreshnessNote</c> / <c>OutputInterventionPrompts</c>）。</summary>
    public const string OpenTag = "<system-reminder>";

    /// <summary>注入块结束标签。</summary>
    public const string CloseTag = "</system-reminder>";

    /// <summary>
    /// 逐行标记文本的哪些行属于注入块（含标签行本身）。
    /// <para>按行扫而不是整段正则：块内可能有空行/代码，但标签永远是**行内配对**的
    /// （引擎 Append 时开始标签自带换行），逐行扫既能覆盖单行标签，也不会被块内内容里的
    /// 尖括号误导。未闭合的开始标签按"到文末都算注入"处理 —— 引擎侧理论上不会出现，
    /// 真出现了也宁可多弱化几行，不要让半个块漏回正文样式。</para>
    /// </summary>
    public static bool[] MarkLines(IReadOnlyList<string> lines)
    {
        var marks = new bool[lines.Count];
        var inside = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var opens = line.Contains(OpenTag, StringComparison.Ordinal);
            var closes = line.Contains(CloseTag, StringComparison.Ordinal);
            if (opens)
            {
                inside = true;
            }

            marks[i] = inside;

            if (closes)
            {
                inside = false;
            }
        }

        return marks;
    }

    /// <summary>文本里是否存在注入块（渲染层据此决定要不要出边界标注行）。</summary>
    public static bool Contains(string? text) =>
        text is { Length: > 0 } && text.Contains(OpenTag, StringComparison.Ordinal);

    /// <summary>
    /// 剥掉标签、返回注入块的可读正文行（供标注行下方展示）。
    /// 标签行整行丢弃；块内其余行原样保留（含空行 — 注入正文里的分段有语义）。
    /// </summary>
    public static IReadOnlyList<string> BodyLines(IEnumerable<string> injectionLines)
    {
        var body = new List<string>();
        foreach (var line in injectionLines)
        {
            var trimmed = line.Trim();
            if (trimmed is OpenTag or CloseTag)
            {
                continue;
            }

            body.Add(StripTags(line));
        }

        return body;
    }

    /// <summary>行内联标签剥离（`&lt;system-reminder&gt;正文` 这种开始标签与文字同行的形态）。</summary>
    public static string StripTags(string line)
    {
        if (!line.Contains(OpenTag, StringComparison.Ordinal) && !line.Contains(CloseTag, StringComparison.Ordinal))
        {
            return line;
        }

        return line.Replace(OpenTag, string.Empty, StringComparison.Ordinal)
            .Replace(CloseTag, string.Empty, StringComparison.Ordinal);
    }

    /// <summary>边界标注文案（详情页/主屏共用 — 一句话说清"这不是文件内容"）。</summary>
    public static string MarkerText(int lineCount) =>
        $"… 引擎注入提示 {lineCount} 行（给模型的说明，非文件内容）";
}
