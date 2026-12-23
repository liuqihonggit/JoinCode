namespace Core.Memdir.ToolHandlers;

/// <summary>
/// 元记忆工具处理器 — LLM 写固定预算元记忆的唯一入口（<c>memory_meta_write</c>）。
/// 通用文件工具对元记忆路径的写入由写入防御链 <c>guard-meta-memory</c> 拦截。
/// </summary>
[McpToolDispatch(ToolCategory.Memory, Optional = true)]
public class MetaMemoryToolHandlers {
    private readonly IMetaMemoryService _metaMemoryService;

    /// <summary>构造元记忆工具处理器。</summary>
    /// <param name="metaMemoryService">元记忆服务。</param>
    public MetaMemoryToolHandlers(IMetaMemoryService metaMemoryService) {
        _metaMemoryService = metaMemoryService ?? throw new ArgumentNullException(nameof(metaMemoryService));
    }

    /// <summary>
    /// 整篇覆盖元记忆；超过固定字节预算时返回失败且不落盘。
    /// </summary>
    [McpTool(MemoryToolNameEnumConstants.MemoryMetaWrite, "Replace the fixed-budget (2K) meta memory; fails when over budget", "memory")]
    public async Task<ToolResult> MemoryMetaWriteAsync(
        [McpToolParameter("Full replacement content for the meta memory file (UTF-8, must fit the byte budget)")] string content,
        CancellationToken cancellationToken = default) {
        if (!JccFeatureFlags.MetaMemoryEnabled || !JccFeatureFlags.MetaMemoryWriteToolEnabled) {
            var disabled = $"元记忆写入工具未启用（需开启总开关 {JccFeatureFlag.MetaMemory} 与子开关 {JccFeatureFlag.MetaMemoryWriteTool}，如设置环境变量 JCC_META_MEMORY=1）；未写入任何内容。";
            return ToolResultBuilder.Error().WithText(disabled).Build();
        }

        var result = await _metaMemoryService.WriteAsync(content ?? string.Empty, cancellationToken).ConfigureAwait(false);
        return result.Success
            ? ToolResultBuilder.Success().WithText(result.Message).Build()
            : ToolResultBuilder.Error().WithText(result.Message).Build();
    }
}