namespace Core.Prompts.Sections;

/// <summary>
/// 结构化任务工作流部分 — 当用户输入包含任务关键词时注入，指导按五步工作流执行任务。
/// </summary>
[PromptSection(Name = "structured_task_workflow",
    Keywords = new[] { "修改", "实现", "重构", "修复", "添加", "更改", "变更", "改造", "改动", "调整", "modify", "implement", "refactor", "fix", "add", "change" },
    InjectOn = PromptSectionInject.Keyword)]
public static class StructuredTaskWorkflowSection {
    /// <summary>
    /// 获取结构化任务工作流的提示词内容
    /// （正文见 resources/prompts/sections/workflow/structured_task_workflow.yml）。
    /// </summary>
    /// <returns>结构化任务工作流提示词文本。</returns>
    public static string GetContent() => SectionResources.Content("structured_task_workflow");

    /// <summary>
    /// 创建结构化任务工作流 Section 实例（内容缓存）。
    /// </summary>
    /// <returns>结构化任务工作流 Section 实例。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("structured_task_workflow", GetContent);
    }
}
