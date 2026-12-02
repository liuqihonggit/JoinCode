namespace Core.Prompts.Sections;

/// <summary>
/// 竞争性提示词部分 - 监控式+精英式+竞技场排名式三合一
/// </summary>
[PromptSection(Name = "competitive_edge",
    InjectOn = PromptSectionInject.AgentMode | PromptSectionInject.CoordinatorMode)]
public static class CompetitiveEdgeSection {
    /// <summary>
    /// 获取 competitive_edge 部分内容；竞争性驱动协议文本
    /// （正文见 resources/prompts/sections/domain/competitive_edge.yml）。
    /// </summary>
    public static string GetContent() => SectionResources.Content("competitive_edge");

    /// <summary>
    /// 创建 competitive_edge 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("competitive_edge", GetContent);
    }
}