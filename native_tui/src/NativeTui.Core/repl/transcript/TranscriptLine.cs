namespace NativeTui.Core.Repl;

/// <summary>
/// transcript 行种类 — 渲染层据此分区着色（对齐主屏"内容类型 → 底色"的视觉语言）。
/// TASK175 缺口修复：此前的快照只有纯文本行，详情页整屏一个色，工具结果/正文/CoT 混在一起读不出边界。
/// </summary>
public enum TranscriptLineKind
{
    /// <summary>普通正文（无专属底色 — 默认前景）。</summary>
    Plain,

    /// <summary>用户消息（含续行 — 满行用户底色，对齐主屏 RenderUser）。</summary>
    User,

    /// <summary>助手正文（Markdown/流式 — 默认前景无底色）。</summary>
    Assistant,

    /// <summary>CoT 思考行（dim 前景 — 保留 ∴ 前缀的弱化层次）。</summary>
    Thinking,

    /// <summary>工具调用标题与参数续行。</summary>
    ToolCall,

    /// <summary>工具结果（摘要 + 全量输出 — 满行展开块底色）。</summary>
    ToolResult,

    /// <summary>工具错误块（满行展开块底色 + 错误前景）。</summary>
    ToolError,

    /// <summary>补丁新增行（满行 diff 新增底色）。</summary>
    DiffAdded,

    /// <summary>补丁删除行（满行 diff 删除底色）。</summary>
    DiffRemoved,

    /// <summary>补丁上下文行 / hunk 头（dim 前景）。</summary>
    DiffContext,

    /// <summary>每轮注入的系统提示词（满行展开块底色 — 与工具结果同一"附注卡片"语汇）。</summary>
    Prompt,

    /// <summary>
    /// 工具结果里的引擎注入块（dim 前景、无底色 — TASK181 D5）。
    /// 这段是引擎写给模型的说明（`&lt;system-reminder&gt;…`），不是文件/命令的真实输出；
    /// 与 <see cref="ToolResult"/> 的满行底色区分开，读者才不会以为文件里就写着这段话。
    /// </summary>
    Injection,

    /// <summary>分组/子代理/进度等元信息行（dim 前景）。</summary>
    Meta,
}

/// <summary>
/// transcript 行 — 文本 + 种类。文本是搜索/导出/重折的唯一依据，种类只影响渲染着色，
/// 二者在投影时一次成型，避免渲染层再猜来源。
/// </summary>
/// <param name="Text">行文本（不含样式）。</param>
/// <param name="Kind">行种类（渲染分区依据）。</param>
public readonly record struct TranscriptLine(string Text, TranscriptLineKind Kind)
{
    /// <summary>纯文本行（无专属着色）。</summary>
    public static TranscriptLine Plain(string text) => new(text, TranscriptLineKind.Plain);
}
