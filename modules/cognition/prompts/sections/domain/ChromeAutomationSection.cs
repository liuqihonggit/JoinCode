namespace Core.Prompts.Sections;

/// <summary>
/// Chrome 浏览器自动化提示词部分
/// <para>全部正文见 <c>resources/prompts/sections/domain/chrome_automation.yml</c>；
/// 本类只保留编排：按名取正文/块，并把工具名作为参数注入。</para>
/// </summary>
[PromptSection(Name = "chrome_automation", Keywords = new[] { "chrome", "浏览器", "browser", "自动化", "网页", "UI自动化", "puppeteer", "playwright", "selenium" }, InjectOn = PromptSectionInject.Keyword)]
public static class ChromeAutomationSection {
    /// <summary>
    /// 基础 Chrome 提示词（正文来自 yml 的 <c>content</c>）。
    /// </summary>
    public static string BaseChromePrompt => SectionResources.Content("chrome_automation");

    /// <summary>
    /// Chrome 工具搜索指令（正文来自 yml 的 <c>tool_search_instructions</c> 块）。
    /// </summary>
    public static string ChromeToolSearchInstructions =>
        SectionResources.RenderBlock("chrome_automation", "tool_search_instructions",
            ("tool_search", SystemToolNameEnumConstants.ToolSearch));

    /// <summary>
    /// JoinCode in Chrome 技能提示（正文来自 yml 的 <c>skill_hint</c> 块）。
    /// </summary>
    public static string ClaudeInChromeSkillHint =>
        SectionResources.RenderBlock("chrome_automation", "skill_hint",
            ("skill", SkillToolNameEnumConstants.Skill));

    /// <summary>
    /// 带 WebBrowser 的 JoinCode in Chrome 技能提示（正文来自 yml 的 <c>skill_hint_with_web_browser</c> 块）。
    /// </summary>
    public static string ClaudeInChromeSkillHintWithWebBrowser =>
        SectionResources.RenderBlock("chrome_automation", "skill_hint_with_web_browser",
            ("skill", SkillToolNameEnumConstants.Skill));

    /// <summary>
    /// 获取 Chrome 系统提示词
    /// </summary>
    public static string GetContent() => BaseChromePrompt;

    /// <summary>
    /// 创建 Chrome 自动化提示词部分
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("chrome_automation", GetContent);
}
