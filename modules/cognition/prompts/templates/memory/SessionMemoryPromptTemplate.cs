
namespace Core.Prompts.Templates.Memory;

/// <summary>
/// 会话记忆提示词模板 - 用于更新会话笔记
/// </summary>
public static class SessionMemoryPromptTemplate {
    private static readonly int MaxSectionLength = FeatureFlagCatalog.GetInt("SessionMemoryPromptTemplate.MaxSectionLength"); // yaml默认 2000
    private static readonly int MaxTotalSessionMemoryTokens = FeatureFlagCatalog.GetInt("SessionMemoryPromptTemplate.MaxTotalSessionMemoryTokens"); // yaml默认 12000

    /// <summary>
    /// 默认会话记忆模板 — 正文来自 <c>resources/prompts/templates/memory/session_memory.yml</c> 的 <c>skeleton</c> 块。
    /// </summary>
    public static string DefaultSessionMemoryTemplate =>
        PromptResourceLoader.Default.GetBlock("session_memory", "skeleton");

    /// <summary>
    /// 获取默认更新提示词
    /// </summary>
    /// <remarks>
    /// 正文来自 <c>resources/prompts/templates/memory/session_memory.yml</c>；
    /// 工具名与分区长度上限由 C# 侧注入，避免 yml 复制枚举常量。
    /// </remarks>
    public static string GetDefaultUpdatePrompt(string notesPath, string currentNotes) {
        return PromptResourceLoader.Default.Render("session_memory", new Dictionary<string, string> {
            ["notes_path"] = notesPath,
            ["current_notes"] = currentNotes,
            ["file_edit_tool"] = FileToolNameEnumConstants.FileEdit,
            ["max_section_length"] = MaxSectionLength.ToString(CultureInfo.InvariantCulture),
        });
    }

    /// <summary>
    /// 分析各部分大小
    /// </summary>
    public static Dictionary<string, int> AnalyzeSectionSizes(string content) {
        var sections = new Dictionary<string, int>();
        var lines = content.Split('\n');
        var currentSection = "";
        var currentContent = new List<string>();

        foreach (var line in lines) {
            if (line.StartsWith("# ")) {
                if (!string.IsNullOrEmpty(currentSection) && currentContent.Count > 0) {
                    var sectionContent = string.Join("\n", currentContent).Trim();
                    sections[currentSection] = RoughTokenCountEstimation(sectionContent);
                }
                currentSection = line;
                currentContent = [];
            } else {
                currentContent.Add(line);
            }
        }

        if (!string.IsNullOrEmpty(currentSection) && currentContent.Count > 0) {
            var sectionContent = string.Join("\n", currentContent).Trim();
            sections[currentSection] = RoughTokenCountEstimation(sectionContent);
        }

        return sections;
    }

    /// <summary>
    /// 生成部分大小提醒
    /// </summary>
    public static string GenerateSectionReminders(Dictionary<string, int> sectionSizes, int totalTokens) {
        var overBudget = totalTokens > MaxTotalSessionMemoryTokens;
        var oversizedSections = sectionSizes
            .Where(x => x.Value > MaxSectionLength)
            .OrderByDescending(x => x.Value)
            .Select(x => $"- \"{x.Key}\" 约为 {x.Value} 个词（限制：{MaxSectionLength}）")
            .ToList();

        if (oversizedSections.Count == 0 && !overBudget) {
            return "";
        }

        var parts = new List<string>();

        if (overBudget) {
            parts.Add($@"
                关键：会话记忆文件当前约为 {totalTokens} 个词，超过了 {MaxTotalSessionMemoryTokens} 个词的最大值。你必须压缩文件以适应此预算。通过删除不太重要的细节、合并相关项目和摘要旧条目来积极缩短超长的部分。优先保持""当前状态""和""错误与修正""准确而详细。
                ");
        }

        if (oversizedSections.Count > 0) {
            parts.Add($@"
                {(overBudget ? "需要压缩的超长部分" : "重要：以下部分超过了每部分限制，必须压缩")}：
                {string.Join("\n", oversizedSections)}
                ");
        }

        return string.Join("", parts);
    }

    /// <summary>
    /// 粗略估算 token 数量
    /// </summary>
    private static int RoughTokenCountEstimation(string text) {
        // 简单估算：每4个字符约1个token
        return text.Length / 4;
    }

    /// <summary>
    /// 构建会话记忆更新提示词
    /// </summary>
    public static string BuildSessionMemoryUpdatePrompt(string currentNotes, string notesPath) {
        var prompt = GetDefaultUpdatePrompt(notesPath, currentNotes);

        // 分析部分大小并生成提醒
        var sectionSizes = AnalyzeSectionSizes(currentNotes);
        var totalTokens = RoughTokenCountEstimation(currentNotes);
        var sectionReminders = GenerateSectionReminders(sectionSizes, totalTokens);

        return prompt + sectionReminders;
    }

    /// <summary>
    /// 截断会话记忆用于压缩
    /// </summary>
    /// <returns>截断后的内容与是否发生过截断</returns>
    public static SessionMemoryTruncation TruncateSessionMemoryForCompact(string content) {
        var lines = content.Split('\n');
        var maxCharsPerSection = MaxSectionLength * 4;
        var outputLines = new List<string>();
        var currentSectionLines = new List<string>();
        var currentSectionHeader = "";
        var wasTruncated = false;

        foreach (var line in lines) {
            if (line.StartsWith("# ")) {
                var result = FlushSessionSection(currentSectionHeader, currentSectionLines, maxCharsPerSection);
                outputLines.AddRange(result.Lines);
                wasTruncated = wasTruncated || result.WasTruncated;
                currentSectionHeader = line;
                currentSectionLines = [];
            } else {
                currentSectionLines.Add(line);
            }
        }

        // 刷新最后一部分
        var finalResult = FlushSessionSection(currentSectionHeader, currentSectionLines, maxCharsPerSection);
        outputLines.AddRange(finalResult.Lines);
        wasTruncated = wasTruncated || finalResult.WasTruncated;

        return new SessionMemoryTruncation(string.Join("\n", outputLines), wasTruncated);
    }

    private static (List<string> Lines, bool WasTruncated) FlushSessionSection(
        string sectionHeader,
        List<string> sectionLines,
        int maxCharsPerSection) {
        if (string.IsNullOrEmpty(sectionHeader)) {
            return (sectionLines, false);
        }

        var sectionContent = string.Join("\n", sectionLines);
        if (sectionContent.Length <= maxCharsPerSection) {
            var lines = new List<string> { sectionHeader };
            lines.AddRange(sectionLines);
            return (lines, false);
        }

        // 在接近限制的行边界处截断
        var charCount = 0;
        var keptLines = new List<string> { sectionHeader };
        foreach (var line in sectionLines) {
            if (charCount + line.Length + 1 > maxCharsPerSection) {
                break;
            }
            keptLines.Add(line);
            charCount += line.Length + 1;
        }
        keptLines.Add("\n[... 部分因长度被截断 ...]");
        return (keptLines, true);
    }
}

/// <summary>
/// 会话记忆截断结果 — 截断后的内容与是否发生过截断
/// </summary>
/// <param name="TruncatedContent">按分节长度上限截断后的内容</param>
/// <param name="WasTruncated">是否至少发生过一次截断</param>
public sealed record SessionMemoryTruncation(string TruncatedContent, bool WasTruncated);