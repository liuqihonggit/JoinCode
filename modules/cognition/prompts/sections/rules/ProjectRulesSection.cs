
namespace Core.Prompts.Sections;

/// <summary>
/// 项目规则部分 - 从项目配置文件加载的规则
/// </summary>
[PromptSection(Name = "project_rules")]
public static class ProjectRulesSection {
    /// <summary>
    /// 获取 project_rules 部分内容；项目配置文件加载的规则，未配置时返回 null
    /// （正文见 resources/prompts/sections/rules/project_rules.yml，路径常量由 C# 注入）。
    /// </summary>
    public static string? GetContent() {
        var projectRules = PromptConfigSnapshot.Current.ProjectRules;
        if (string.IsNullOrWhiteSpace(projectRules)) {
            return null;
        }

        return SectionResources.Render("project_rules",
            ("app_data_folder", AppDataConstants.AppDataFolder),
            ("rules_folder", AppDataConstants.RulesFolderName),
            ("project_rules_file", AppDataConstants.ProjectRulesFileName),
            ("project_rules", projectRules));
    }

    /// <summary>
    /// 创建 project_rules 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("project_rules", GetContent);
}