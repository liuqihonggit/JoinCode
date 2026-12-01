namespace Core.Prompts.Sections;

/// <summary>
/// 主动工作部分 - 自主工作模式
/// </summary>
[PromptSection(Name = "proactive")]
public static class ProactiveSection {
    /// <summary>
    /// 创建自主工作 Section 实例（内容缓存；正文见 resources/prompts/sections/workflow/proactive.yml，
    /// Sleep 工具名由 C# 注入）。
    /// </summary>
    /// <returns>自主工作 Section 实例。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("proactive", () =>
            SectionResources.Render("proactive", ("sleep_tool", SystemToolNameEnumConstants.Sleep)));
    }
}
