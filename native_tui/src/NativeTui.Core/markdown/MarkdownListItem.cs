namespace NativeTui.Core.Markdown;

/// <summary>
/// 列表项 — 项内容为子块序列（通常一个段落，嵌套列表为其后子块）。
/// TASK418：Checked 为任务列表勾选态 — true=已勾选、false=未勾选、null=普通列表项；
/// InProgress=true 表示进行中（▶ 前缀），仅当 Checked=null 时使用。
/// </summary>
/// <param name="Children">项内容子块序列。</param>
/// <param name="Checked">勾选态（null = 普通列表项；TASK418 任务列表复选框）。</param>
/// <param name="InProgress">是否进行中（TASK418，▶ 前缀）。</param>
public sealed record MarkdownListItem(
    IReadOnlyList<MarkdownBlock> Children,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Checked = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool InProgress = false);
