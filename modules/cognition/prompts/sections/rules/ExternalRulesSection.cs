
namespace Core.Prompts.Sections;

/// <summary>
/// 始终应用的外部规则的提示词部分。
/// </summary>
[PromptSection(Name = "external_rules")]
public static class ExternalRulesSection {
    /// <summary>
    /// 获取 external_rules 部分内容；始终应用的外部规则，无规则时返回 null。
    /// </summary>
    public static string? GetContent() {
        var externalRules = PromptConfigSnapshot.Current.ExternalRules;
        if (externalRules is null || externalRules.Count == 0) return null;

        var alwaysApplyRules = new List<ExternalRuleEntry>();
        foreach (var rule in externalRules) {
            if (rule.AlwaysApply) alwaysApplyRules.Add(rule);
        }

        if (alwaysApplyRules.Count == 0) return null;

        var sb = new StringBuilder();
        sb.AppendLine(SectionResources.Block("external_rules", "title"));
        sb.AppendLine();
        sb.AppendLine(SectionResources.Block("external_rules", "source_note"));
        sb.AppendLine();
        sb.AppendLine("<external_rules>");

        foreach (var rule in alwaysApplyRules) {
            sb.AppendLine($"<rule name=\"{XmlTag.EscapeAttribute(rule.Name)}\" source=\"{XmlTag.EscapeAttribute(rule.SourcePath)}\">");
            sb.AppendLine($"## {rule.Name}");
            sb.AppendLine();
            sb.AppendLine(rule.Content);
            sb.AppendLine("</rule>");
            sb.AppendLine();
        }

        sb.AppendLine("</external_rules>");
        sb.AppendLine();
        sb.AppendLine(SectionResources.Block("external_rules", "footer"));

        return sb.ToString();
    }

    /// <summary>
    /// 创建 external_rules 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("external_rules", GetContent);
}