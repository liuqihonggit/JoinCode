namespace Core.Memdir.ToolHandlers;

/// <summary>
/// 项目记忆主题工具处理器 — ADR 0249 唯一索引/主题写入入口（<c>memory_topic_write</c> / <c>memory_topic_archive</c>）。
/// </summary>
[McpToolDispatch(ToolCategory.Memory, Optional = true)]
public class MemoryTopicToolHandlers {
    private readonly IMemoryTopicService _topicService;

    /// <summary>构造主题工具处理器。</summary>
    /// <param name="topicService">主题记忆服务。</param>
    public MemoryTopicToolHandlers(IMemoryTopicService topicService) {
        _topicService = topicService ?? throw new ArgumentNullException(nameof(topicService));
    }

    /// <summary>写入或更新主题并重建索引；索引超字符预算时整体失败且不落盘。</summary>
    /// <param name="slug">主题 slug（小写字母/数字/-/_）。</param>
    /// <param name="title">主题标题。</param>
    /// <param name="summary">索引一行摘要。</param>
    /// <param name="content">主题完整正文。</param>
    /// <param name="type">记忆类型（user/feedback/project/reference，可选）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [McpTool(MemoryToolNameEnumConstants.MemoryTopicWrite, "Write or update a project memory topic file and rebuild the MEMORY.md index; fails without writing when index exceeds budget", "memory")]
    public async Task<ToolResult> MemoryTopicWriteAsync(
        [McpToolParameter("Topic slug: lowercase ascii letters/digits/-/_, 1-64 chars, cannot be memory or archive")] string slug,
        [McpToolParameter("Topic title shown in the MEMORY.md index (max 80 chars)")] string title,
        [McpToolParameter("One-line summary shown as the index hook (max 140 chars)")] string summary,
        [McpToolParameter("Full topic body content")] string content,
        [McpToolParameter("Optional memory type: user, feedback, project (default), or reference")] string? type = null,
        CancellationToken cancellationToken = default) {
        if (!JccFeatureFlags.MetaMemoryEnabled || !JccFeatureFlags.MetaMemoryTopicLayersEnabled) {
            return ToolResultBuilder.Error().WithText("主题记忆工具未启用（需开启总开关 MetaMemory 与子开关 MetaMemoryTopicLayers）；未写入任何内容。").Build();
        }
        if (!JccFeatureFlags.MetaMemoryWriteToolEnabled) {
            return ToolResultBuilder.Error().WithText("主题记忆写入工具未启用（需开启子开关 MetaMemoryWriteTool）；未写入任何内容。").Build();
        }

        var result = await _topicService.WriteTopicAsync(slug, title, summary, content, type, cancellationToken).ConfigureAwait(false);
        return result.Success
            ? ToolResultBuilder.Success().WithText(result.Message).Build()
            : ToolResultBuilder.Error().WithText(result.Message).Build();
    }

    /// <summary>归档主题并从索引移除（移动到 archive 目录，不删除）。</summary>
    /// <param name="slug">主题 slug。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [McpTool(MemoryToolNameEnumConstants.MemoryTopicArchive, "Archive a project memory topic file into .jcc/memory/archive and remove its MEMORY.md index line", "memory")]
    public async Task<ToolResult> MemoryTopicArchiveAsync(
        [McpToolParameter("Topic slug to archive")] string slug,
        CancellationToken cancellationToken = default) {
        if (!JccFeatureFlags.MetaMemoryEnabled || !JccFeatureFlags.MetaMemoryTopicLayersEnabled) {
            return ToolResultBuilder.Error().WithText("主题记忆工具未启用（需开启总开关 MetaMemory 与子开关 MetaMemoryTopicLayers）；未做任何修改。").Build();
        }
        if (!JccFeatureFlags.MetaMemoryWriteToolEnabled) {
            return ToolResultBuilder.Error().WithText("主题记忆写入工具未启用（需开启子开关 MetaMemoryWriteTool）；未做任何修改。").Build();
        }

        var result = await _topicService.ArchiveTopicAsync(slug, cancellationToken).ConfigureAwait(false);
        return result.Success
            ? ToolResultBuilder.Success().WithText(result.Message).Build()
            : ToolResultBuilder.Error().WithText(result.Message).Build();
    }
}