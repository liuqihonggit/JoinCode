namespace Core.Prompts.Sections;

/// <summary>
/// 事实追问模式 — 当用户发起任务型请求时注入，引导 Agent 主动追问缺失信息
/// 关键词触发：帮/写/分析/总结/规划/设计/生成/制作/优化/重构/修复/实现
/// </summary>
[PromptSection(Name = "fact_inquiry", InjectOn = PromptSectionInject.Keyword)]
public static class FactInquirySection {
    /// <summary>
    /// 事实追问规则提示词
    /// </summary>
    public static string GetContent() => SectionResources.Content("fact_inquiry");

    /// <summary>
    /// 创建事实追问提示词部分
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("fact_inquiry", GetContent);
}