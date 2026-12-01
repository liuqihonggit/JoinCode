namespace Core.Prompts.Sections;

/// <summary>
/// 任务执行部分 - 如何执行任务
/// </summary>
[PromptSection(Name = "doing_tasks")]
public static class DoingTasksSection {
    /// <summary>
    /// 创建任务执行 Section 实例（内容缓存；正文见 resources/prompts/sections/workflow/doing_tasks.yml）。
    /// </summary>
    /// <returns>任务执行 Section 实例。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("doing_tasks", () => SectionResources.Content("doing_tasks"));
    }
}
