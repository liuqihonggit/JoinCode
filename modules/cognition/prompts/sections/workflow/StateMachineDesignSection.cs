namespace Core.Prompts.Sections;

/// <summary>
/// 状态机设计规范部分 - 先表后图再代码（按关键词触发注入，不进首次提示词）
/// </summary>
[PromptSection(Name = "state_machine_design",
    InjectOn = PromptSectionInject.Keyword)]
public static class StateMachineDesignSection {
    /// <summary>
    /// 获取状态机设计规范部分的提示词内容
    /// （正文见 resources/prompts/sections/workflow/state_machine_design.yml）。
    /// </summary>
    /// <returns>状态机设计规范文本（图模板/七项评审表/代码落点/自检）。</returns>
    public static string GetContent() => SectionResources.Content("state_machine_design");
}
