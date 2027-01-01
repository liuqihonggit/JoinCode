namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 提示词资源类别 — 对应 <c>resources/prompts/</c> 下的四个子目录与内嵌资源前缀。
/// </summary>
public enum PromptResourceKind {
    /// <summary>独立 LLM 调用的完整 system prompt（对应 <c>templates/</c>）。</summary>
    [EnumValue("template")]
    Template,
    /// <summary>系统提示词分区组件（对应 <c>sections/</c>）。</summary>
    [EnumValue("section")]
    Section,
    /// <summary>D-ToT 状态机节点使用的提示词（对应 <c>dtot/</c>）。</summary>
    [EnumValue("dtot")]
    DToT,
    /// <summary>按槽位注入的提示词片段（对应 <c>fragments/</c>，ADR 0269）。</summary>
    [EnumValue("fragment")]
    Fragment,
}

/// <summary>
/// 单条提示词资源 — yml 解析后的只读快照。
/// </summary>
/// <param name="Name">唯一标识，同时必须是文件名（不含扩展名），全局不可重复。</param>
/// <param name="Kind">资源类别。</param>
/// <param name="Category">业务分类（如 <c>memory</c> / <c>plan</c>），可为空。</param>
/// <param name="Description">模板用途描述。</param>
/// <param name="Version">内容版本号，改内容必须递增。</param>
/// <param name="Parameters">正文允许出现的 <c>{{参数}}</c> 白名单。</param>
/// <param name="Content">主正文（块字面量，保留换行）。</param>
/// <param name="Blocks">
/// 附加静态文本块（如分节骨架、前置/收尾说明），键为块名。
/// 块不做加载期占位符校验——它可能包含示例用的字面量 <c>{{...}}</c>；
/// 由调用方决定用 <c>GetBlock</c> 原样取用还是用 <c>RenderBlock</c> 渲染（渲染时缺参即抛错）。
/// </param>
/// <param name="Slots">片段归属的槽位（仅 <see cref="PromptResourceKind.Fragment"/> 非空，其余类别恒为空）。</param>
/// <param name="Priority">同槽片段排序优先级，数值大者先出现（仅 <see cref="PromptResourceKind.Fragment"/> 有意义）。</param>
/// <param name="Source">来源标识（<c>embedded:资源名</c> 或外部文件绝对路径）。</param>
public sealed record PromptResource(
    string Name,
    PromptResourceKind Kind,
    string? Category,
    string Description,
    int Version,
    IReadOnlyList<string> Parameters,
    string Content,
    IReadOnlyDictionary<string, string> Blocks,
    IReadOnlyList<PromptSlot> Slots,
    int Priority,
    string Source) {
    /// <summary>片段未声明 <c>priority</c> 时的默认优先级。</summary>
    public const int DefaultPriority = 50;
}
