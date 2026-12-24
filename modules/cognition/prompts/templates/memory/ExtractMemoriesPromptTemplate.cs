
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
    /// 构建索引+主题分层模式的项目记忆提取提示词（ADR 0249）。
    /// </summary>
    /// <param name="newMessageCount">最近待分析消息估算数。</param>
    /// <param name="indexContent">当前索引正文。</param>
    /// <param name="maxChars">索引字符预算。</param>
    /// <param name="manifest">现有主题清单。</param>
    /// <returns>子代理提示词。</returns>
    public static string BuildTopicMemoryUpdatePrompt(int newMessageCount, string indexContent, int maxChars, string manifest) {
        var catalog = PromptResourceLoader.Default;
        return catalog.RenderBlock(ResourceName, "topic_memory_update", new Dictionary<string, string> {
            ["topic_new_message_count"] = newMessageCount.ToString(CultureInfo.InvariantCulture),
            ["topic_index_path"] = MetaMemoryContract.GetIndexDisplayPath(),
            ["topic_dir"] = MetaMemoryContract.GetMemoryDirectoryDisplayPath(),
            ["topic_index_content"] = string.IsNullOrWhiteSpace(indexContent) ? "（当前索引为空）" : indexContent,
            ["topic_index_chars"] = MetaMemoryContract.CountChars(indexContent).ToString(CultureInfo.InvariantCulture),
            ["topic_max_chars"] = maxChars.ToString(CultureInfo.InvariantCulture),
            ["topic_manifest"] = string.IsNullOrWhiteSpace(manifest) ? "（当前没有主题文件）" : manifest,
            ["topic_write_tool"] = MemoryToolNameEnumConstants.MemoryTopicWrite,
            ["topic_archive_tool"] = MemoryToolNameEnumConstants.MemoryTopicArchive,
        });
    }

    /// <summary>
    /// 构建固定预算元记忆合并提示词（合并写入 .jcc/MEMORY.md，唯一工具 memory_meta_write）。
    /// </summary>
    /// <param name="newMessageCount">最近待分析消息估算数。</param>
    /// <param name="currentContent">当前元记忆完整正文（空内容用占位文本）。</param>
    /// <param name="maxChars">Unicode 字符预算。</param>
    /// <returns>子代理提示词。</returns>
    public static string BuildMetaMemoryUpdatePrompt(int newMessageCount, string currentContent, int maxChars) {
        var catalog = PromptResourceLoader.Default;
        var content = string.IsNullOrEmpty(currentContent) ? "（当前为空）" : currentContent;
        return catalog.RenderBlock(ResourceName, "meta_memory_update", new Dictionary<string, string> {
            ["new_message_count"] = newMessageCount.ToString(CultureInfo.InvariantCulture),
            ["meta_current_content"] = content,
            ["meta_current_chars"] = MetaMemoryContract.CountChars(currentContent).ToString(CultureInfo.InvariantCulture),
            ["meta_max_chars"] = maxChars.ToString(CultureInfo.InvariantCulture),
            ["meta_write_tool"] = MemoryToolNameEnumConstants.MemoryMetaWrite,
        });
    }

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
