namespace Core.Prompts.Sections;

/// <summary>
/// 编码推荐配置部分 - 架构选型/效率/编译详细配置（按关键词触发注入，不进首次提示词）
/// </summary>
[PromptSection(Name = "coding_config",
    InjectOn = PromptSectionInject.Keyword,
    Keywords = new[] {
        "性能", "架构", "效率", "编译", "队列", "缓存",
        "热路径", "扫盘", "字典", "状态机", "中间件", "异步锁", "断点续传",
        "AOT", "GC", "SIMD", "NativeAOT", "LRU", "0-GC", "多线程"
    })]
public static class CodingConfigSection {
    /// <summary>
    /// 获取编码推荐配置部分的提示词内容
    /// （正文见 resources/prompts/sections/workflow/coding_config.yml）。
    /// </summary>
    /// <returns>编码推荐配置文本（架构选型/效率/编译）。</returns>
    public static string GetContent() => SectionResources.Content("coding_config");
}
