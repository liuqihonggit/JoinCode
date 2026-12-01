namespace Core.Prompts.Sections;

/// <summary>
/// 事实追问模式 — 当用户发起任务型请求时注入，引导 Agent 主动追问缺失信息
/// 关键词触发：帮/写/分析/总结/规划/设计/生成/制作/优化/重构/修复/实现
/// </summary>
[PromptSection(Name = "fact_inquiry", Keywords = new[] { "写一", "做一", "分析", "总结", "规划", "设计方案", "生成", "制作", "周报", "报告", "文档", "方案", "整理", "梳理", "analyze", "summarize", "plan", "generate", "report", "document", "帮我" }, InjectOn = PromptSectionInject.Keyword)]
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