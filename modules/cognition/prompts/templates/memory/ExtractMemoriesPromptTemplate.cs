
namespace Core.Prompts.Templates.Memory;

/// <summary>
/// 记忆提取子代理的提示词模板
/// </summary>
/// <remarks>
/// 消费者: ExtractMemoriesCallback → IForkSubAgentManager.ForkAsync()。
/// 正文与全部静态分区来自 <c>resources/prompts/templates/memory/extract_memories.yml</c>，
/// C# 只负责选择分区、注入工具名与拼装顺序。
/// </remarks>
public static class ExtractMemoriesSection {
    private const string ResourceName = "extract_memories";

    /// <summary>
    /// 构建记忆提取提示词（仅自动记忆模式）
    /// </summary>
    public static string BuildExtractAutoOnlyPrompt(int newMessageCount, string existingMemories, bool skipIndex = false) =>
        BuildPrompt(newMessageCount, existingMemories, skipIndex, combined: false);

    /// <summary>
    /// 构建记忆提取提示词（组合模式：自动记忆 + 团队记忆）
    /// </summary>
    public static string BuildExtractCombinedPrompt(int newMessageCount, string existingMemories, bool skipIndex = false) =>
        BuildPrompt(newMessageCount, existingMemories, skipIndex, combined: true);

    private static string BuildPrompt(int newMessageCount, string existingMemories, bool skipIndex, bool combined) {
        var catalog = PromptResourceLoader.Default;
        var frontmatter = catalog.GetBlock(ResourceName, "frontmatter_example");

        var howToSaveBlock = (combined, skipIndex) switch {
            (true, true) => "how_to_save_combined_without_index",
            (true, false) => "how_to_save_combined_with_index",
            (false, true) => "how_to_save_without_index",
            _ => "how_to_save_with_index",
        };

        var arguments = new Dictionary<string, string> {
            ["opener"] = BuildOpener(newMessageCount, existingMemories),
            ["auto_only_intro"] = catalog.GetBlock(ResourceName, "auto_only_intro"),
            ["combined_intro"] = catalog.GetBlock(ResourceName, "combined_intro"),
            ["types_section"] = catalog.GetBlock(ResourceName, combined ? "types_combined" : "types_individual"),
            ["what_not_to_save"] = catalog.GetBlock(ResourceName, "what_not_to_save"),
            ["combined_extra_rule"] = catalog.GetBlock(ResourceName, "combined_extra_rule"),
            ["how_to_save"] = catalog.RenderBlock(ResourceName, howToSaveBlock, new Dictionary<string, string> {
                ["frontmatter_example"] = frontmatter,
            }),
        };

        return combined
            ? catalog.RenderBlock(ResourceName, "combined_scaffold", arguments)
            : catalog.Render(ResourceName, arguments);
    }

    /// <summary>
    /// 构建开场白
    /// </summary>
    private static string BuildOpener(int newMessageCount, string existingMemories) {
        var catalog = PromptResourceLoader.Default;
        var manifest = string.IsNullOrEmpty(existingMemories)
            ? string.Empty
            : catalog.RenderBlock(ResourceName, "manifest", new Dictionary<string, string> {
                ["existing_memories"] = existingMemories,
            });
        if (!string.IsNullOrEmpty(manifest)) {
            manifest = XmlTag.Wrap("existing_manifest", $"\n{manifest.TrimEnd()}\n");
        }

        return catalog.RenderBlock(ResourceName, "opener", new Dictionary<string, string> {
            ["new_message_count"] = newMessageCount.ToString(CultureInfo.InvariantCulture),
            ["file_read_tool"] = FileToolNameEnumConstants.FileRead,
            ["file_edit_tool"] = FileToolNameEnumConstants.FileEdit,
            ["file_write_tool"] = FileToolNameEnumConstants.FileWrite,
            ["grep_tool"] = SearchToolNameEnumConstants.Grep,
            ["glob_tool"] = SearchToolNameEnumConstants.Glob,
            ["bash_tool"] = ShellToolNameEnumConstants.Bash,
            ["agent_tool"] = AgentToolNameEnumConstants.Agent,
            ["existing_manifest"] = manifest,
        });
    }
}
