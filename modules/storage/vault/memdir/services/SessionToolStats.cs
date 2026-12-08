namespace Memdir.Services;

    /// <summary>会话工具/语言/错误分类统计。</summary>
    internal sealed record SessionToolStats(
        Dictionary<string, int> ToolCounts,
        Dictionary<string, int> Languages,
        Dictionary<string, int> ToolErrorCategories);
