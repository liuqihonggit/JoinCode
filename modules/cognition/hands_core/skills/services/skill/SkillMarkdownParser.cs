namespace Core.Skills;

/// <summary>SKILL.md 解析结果 — 无效文件带非空错误列表，供调用方把原因报给用户。</summary>
/// <param name="Skill">解析成功的技能定义；失败为 null。</param>
/// <param name="Errors">无法加载的原因（中文、可直接指导修复）。</param>
internal sealed record SkillMarkdownParseResult(SkillDefinition? Skill, IReadOnlyList<string> Errors);

/// <summary>
/// SKILL.md 解析器 — frontmatter（name/description/tags/allowed_tools/context/isolation/model/effort/agent/disable_model_invocation）+ 正文。
/// <para>内置技能资源与用户技能目录共用同一套解析规则，避免两条路径字段支持不一致。</para>
/// </summary>
internal static class SkillMarkdownParser {
    /// <summary>解析 SKILL.md 文本。</summary>
    /// <param name="content">文件全文。</param>
    /// <param name="sourcePath">来源路径（用户文件真实路径，或 <c>builtin:资源名</c>）。</param>
    /// <param name="fallbackName">frontmatter 没写 name 时的兜底名（用户目录取目录名；空则报错）。</param>
    public static SkillMarkdownParseResult Parse(string content, string sourcePath, string? fallbackName = null) {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(content)) {
            errors.Add("技能文件为空");
            return new(null, errors);
        }

        var (frontmatter, body) = SplitFrontmatter(content, errors);
        var name = ResolveName(frontmatter, fallbackName);
        var description = frontmatter.TryGetValue("description", out var rawDescription) ? rawDescription : string.Empty;

        if (string.IsNullOrWhiteSpace(name)) errors.Add("frontmatter 缺少 name");
        if (string.IsNullOrWhiteSpace(description)) errors.Add("frontmatter 缺少 description（模型据此判断何时使用该技能）");
        if (string.IsNullOrWhiteSpace(body)) errors.Add("技能正文为空（frontmatter 之后需要写步骤说明）");
        if (errors.Count > 0 || name is null) return new(null, errors);

        return new(BuildSkill(frontmatter, body, name, description, sourcePath), errors);
    }

    private static (Dictionary<string, string> Frontmatter, string Body) SplitFrontmatter(string content, List<string> errors) {
        var frontmatter = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!content.StartsWith("---", StringComparison.Ordinal)) {
            errors.Add("缺少 frontmatter：文件必须以 --- 开头，并写明 name 与 description");
            return (frontmatter, content);
        }

        var endIndex = content.IndexOf("\n---", 3, StringComparison.Ordinal);
        if (endIndex < 0) {
            errors.Add("frontmatter 未闭合：缺少结尾的 --- 行");
            return (frontmatter, content);
        }

        foreach (var line in content[3..endIndex].Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            ParseFrontmatterLine(line, frontmatter);
        }
        return (frontmatter, content[(endIndex + 4)..].Trim());
    }

    private static void ParseFrontmatterLine(string line, Dictionary<string, string> frontmatter) {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#')) return;
        var colonIndex = trimmed.IndexOf(':');
        if (colonIndex <= 0) return;
        var key = trimmed[..colonIndex].Trim();
        var value = trimmed[(colonIndex + 1)..].Trim().Trim('"', '\'');
        frontmatter[key] = value;
    }

    private static string? ResolveName(Dictionary<string, string> frontmatter, string? fallbackName) {
        var name = frontmatter.TryGetValue("name", out var rawName) && !string.IsNullOrWhiteSpace(rawName) ? rawName : fallbackName;
        return string.IsNullOrWhiteSpace(name) || name.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private static SkillDefinition BuildSkill(
        Dictionary<string, string> frontmatter,
        string body,
        string name,
        string description,
        string sourcePath) {
        var version = GetOptional(frontmatter, "version") ?? "1.0";
        return new SkillDefinition {
            Name = name,
            Description = description,
            Version = version,
            Parameters = new Dictionary<string, SkillParameter>(),
            Steps = [
                new SkillStep { Id = "execute", Type = SkillStepType.Prompt, Prompt = body, Description = description }
            ],
            Tags = ParseTags(frontmatter),
            AllowedTools = ParseList(frontmatter, "allowed_tools", "allowed-tools"),
            Model = GetOptional(frontmatter, "model"),
            Effort = GetOptional(frontmatter, "effort"),
            Agent = GetOptional(frontmatter, "agent"),
            DisableModelInvocation = ParseBool(frontmatter, "disable_model_invocation", "disable-model-invocation"),
            Context = frontmatter.TryGetValue("context", out var ctx) && SkillExecutionModeExtensions.FromValue(ctx) is { } contextMode
                ? contextMode
                : SkillExecutionMode.Inline,
            Isolation = frontmatter.TryGetValue("isolation", out var iso) && AgentIsolationModeExtensions.FromValue(iso) is { } isolationMode
                ? isolationMode
                : AgentIsolationMode.None,
            SourcePath = sourcePath,
            SourceFormat = SkillSourceFormat.Markdown
        };
    }

    private static string? GetOptional(Dictionary<string, string> frontmatter, string key)
        => frontmatter.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static bool ParseBool(Dictionary<string, string> frontmatter, string key, string alias)
        => (frontmatter.TryGetValue(key, out var value) || frontmatter.TryGetValue(alias, out value))
           && bool.TryParse(value, out var parsed) && parsed;

    private static IReadOnlyList<string> ParseTags(Dictionary<string, string> frontmatter) {
        if (!frontmatter.TryGetValue("tags", out var value) || string.IsNullOrWhiteSpace(value)) {
            return Array.Empty<string>();
        }
        var raw = value.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return SkillTagVocabulary.NormalizeTags(raw);
    }

    private static IReadOnlyList<string> ParseList(Dictionary<string, string> frontmatter, params string[] keys) {
        foreach (var key in keys) {
            if (frontmatter.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) {
                return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
        }
        return Array.Empty<string>();
    }
}
