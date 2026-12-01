namespace Core.Prompts.Sections;

/// <summary>
/// 上下文压缩部分 - 关于对话压缩的说明
/// </summary>
[PromptSection(Name = "context_compression")]
public static class ContextCompressionSection {
    /// <summary>
    /// 创建 context_compression 提示词部分（正文见 resources/prompts/sections/memory/context_compression.yml）。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("context_compression", () => SectionResources.Content("context_compression"));
    }
}