namespace Core.Prompts.Sections;

/// <summary>
/// 基于 glob 模式匹配的文件相关规则的提示词部分。
/// </summary>
[PromptSection(Name = "glob_rules", IsDynamic = true)]
public static class GlobRulesSection {
    /// <summary>
    /// 获取 glob_rules 部分内容；基于 glob 模式匹配的文件相关规则，无匹配时返回 null。
    /// </summary>
    public static string? GetContent() {
        var externalRules = PromptConfigSnapshot.Current.ExternalRules;
        var fileContext = PromptConfigSnapshot.Current.FileContext;
        if (fileContext is null) return null;

        if (externalRules is null || externalRules.Count == 0) return null;

        var filePaths = fileContext.CurrentFilePaths;
        if (filePaths.Count == 0) return null;

        var matchingRules = new List<ExternalRuleEntry>();

        foreach (var rule in externalRules) {
            if (string.IsNullOrEmpty(rule.Globs)) continue;

            var patterns = rule.Globs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var pattern in patterns) {
                var matched = false;
                foreach (var filePath in filePaths) {
                    var fileName = Path.GetFileName(filePath);
                    if (MatchesGlobPattern(fileName, pattern) || MatchesGlobPattern(filePath, pattern)) {
                        matchingRules.Add(rule);
                        matched = true;
                        break;
                    }
                }

                if (matched) break;
            }
        }

        if (matchingRules.Count == 0) return null;

        var sb = new StringBuilder();
        sb.AppendLine(SectionResources.Block("glob_rules", "title"));
        sb.AppendLine();
        sb.AppendLine(SectionResources.Block("glob_rules", "source_note"));
        sb.AppendLine();
        sb.AppendLine("<external_rules>");

        foreach (var rule in matchingRules) {
            sb.AppendLine($"<rule name=\"{XmlTag.EscapeAttribute(rule.Name)}\" source=\"{XmlTag.EscapeAttribute(rule.SourcePath)}\">");
            sb.AppendLine($"## {rule.Name}");
            if (!string.IsNullOrEmpty(rule.Description)) {
                sb.AppendLine(SectionResources.RenderBlock("glob_rules", "scenario", ("description", rule.Description)));
            }
            sb.AppendLine();
            sb.AppendLine(rule.Content);
            sb.AppendLine("</rule>");
            sb.AppendLine();
        }

        sb.AppendLine("</external_rules>");
        sb.AppendLine();
        sb.AppendLine(SectionResources.Block("glob_rules", "footer"));

        return sb.ToString();
    }

    /// <summary>
    /// 创建 glob_rules 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("glob_rules", GetContent);

    private static bool MatchesGlobPattern(string input, string pattern) {
        if (string.IsNullOrEmpty(pattern) || string.IsNullOrEmpty(input)) return false;

        if (!pattern.Contains('*', StringComparison.Ordinal) && !pattern.Contains('?', StringComparison.Ordinal)) {
            return input.Equals(pattern, StringComparison.OrdinalIgnoreCase);
        }

        var regexPattern = Regex.Escape(pattern)
            .Replace("\\*", ".*", StringComparison.Ordinal)
            .Replace("\\?", ".", StringComparison.Ordinal);

        try {
            return Regex.IsMatch(input, $"^{regexPattern}$", RegexOptions.IgnoreCase);
        } catch {
            return false;
        }
    }
}