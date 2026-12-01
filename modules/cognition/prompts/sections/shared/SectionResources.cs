namespace Core.Prompts.Sections;

/// <summary>
/// 段落正文读取入口 — 全部正文来自 <c>resources/prompts/sections/**/*.yml</c>（内嵌资源）。
/// <para>
/// 段落类只保留编排逻辑（按运行模式决定要不要、注入哪些动态值），静态正文一律放 yml：
/// 改一句话不必重编译，也能用 <c>JCC_PROMPT_DIR</c> 外部同名覆盖调优。
/// </para>
/// <para>
/// 失败一律 fail-closed（缺文件、缺块、缺参数直接抛错），详见 <see cref="PromptResourceCatalog"/>。
/// </para>
/// </summary>
internal static class SectionResources {
    /// <summary>取段落主正文（不含参数渲染）。</summary>
    /// <param name="name">段落名（等于 <c>[PromptSection(Name = ...)]</c>）。</param>
    /// <returns>正文。</returns>
    public static string Content(string name) => PromptResourceLoader.Default.GetContent(name);

    /// <summary>取段落主正文并渲染参数。</summary>
    /// <param name="name">段落名。</param>
    /// <param name="arguments">占位符参数（必须与 yml <c>params</c> 声明一致）。</param>
    /// <returns>渲染后的正文。</returns>
    public static string Render(string name, params (string Key, string Value)[] arguments) {
        var map = new Dictionary<string, string>(arguments.Length, StringComparer.Ordinal);
        foreach (var (key, value) in arguments) {
            map[key] = value;
        }
        return PromptResourceLoader.Default.Render(name, map);
    }

    /// <summary>取段落附加文本块原文。</summary>
    /// <param name="name">段落名。</param>
    /// <param name="block">块名。</param>
    /// <returns>块正文。</returns>
    public static string Block(string name, string block) => PromptResourceLoader.Default.GetBlock(name, block);

    /// <summary>取段落附加文本块并渲染参数。</summary>
    /// <param name="name">段落名。</param>
    /// <param name="block">块名。</param>
    /// <param name="arguments">占位符参数。</param>
    /// <returns>渲染后的块正文。</returns>
    public static string RenderBlock(string name, string block, params (string Key, string Value)[] arguments) {
        var map = new Dictionary<string, string>(arguments.Length, StringComparer.Ordinal);
        foreach (var (key, value) in arguments) {
            map[key] = value;
        }
        return PromptResourceLoader.Default.RenderBlock(name, block, map);
    }

    /// <summary>
    /// 把文本块按行拆成条目列表 — 供 items 循环类段落使用（yml 一个条目一行，渲染时再统一加前缀）。
    /// </summary>
    /// <param name="name">段落名。</param>
    /// <param name="block">块名。</param>
    /// <returns>去掉空行、逐条 trim 后的条目列表。</returns>
    public static IReadOnlyList<string> Lines(string name, string block) => SplitLines(Block(name, block));

    /// <summary>
    /// 把一段多行文本拆成条目列表。
    /// </summary>
    /// <param name="text">多行文本（通常来自 <see cref="RenderBlock"/> 的渲染结果）。</param>
    /// <returns>去掉空行、逐条 trim 后的条目列表。</returns>
    public static IReadOnlyList<string> SplitLines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
