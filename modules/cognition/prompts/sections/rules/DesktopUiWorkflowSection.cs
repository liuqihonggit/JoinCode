namespace Core.Prompts.Sections;

/// <summary>
/// 桌面客户端界面工作流短提示（关键词触发注入）：判类型→布局→对齐→圆角→颜色与可读性→截图→微调→循环验证。
/// </summary>
[PromptSection(Name = "desktop_ui_workflow",
    InjectOn = PromptSectionInject.Keyword)]
public static class DesktopUiWorkflowSection {
    /// <summary>
    /// 获取桌面客户端界面工作流短提示内容（正文见 resources/prompts/sections/rules/desktop_ui_workflow.yml）。
    /// </summary>
    /// <returns>桌面客户端界面工作流短提示文本。</returns>
    public static string GetContent() => SectionResources.Content("desktop_ui_workflow");
}