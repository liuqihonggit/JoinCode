namespace Core.Prompts.Sections;

/// <summary>
/// 系统提醒部分 - 关于system-reminder标签的说明
/// </summary>
[PromptSection(Name = "system_reminders")]
public static class SystemRemindersSection {
    /// <summary>
    /// 创建系统提醒提示词部分（正文见 resources/prompts/sections/system/system_reminders.yml）。
    /// </summary>
    /// <returns>缓存系统提示词部分。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("system_reminders", () => SectionResources.Content("system_reminders"));
    }
}
