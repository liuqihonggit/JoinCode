namespace Core.Skills;

/// <summary>
/// 内置技能目录 — 随程序嵌入的 SKILL.md 资源（resources/skills/&lt;name&gt;/SKILL.md）。
/// <para>新增内置技能只需在 resources/skills 下添加 SKILL.md 并重新编译，不改 C# 代码。</para>
/// </summary>
internal static class BundledSkillCatalog {
    private const string ResourcePrefix = "JoinCode.Skills.Bundled.";

    /// <summary>加载全部内置技能资源；解析失败的文件写入 <paramref name="issues"/> 供 /skills 置顶展示。</summary>
    /// <param name="issues">加载失败记录收集器（可为 null）。</param>
    public static IReadOnlyList<SkillDefinition> LoadAll(List<SkillLoadIssue>? issues = null) {
        var results = new List<SkillDefinition>();
        var assembly = typeof(BundledSkillCatalog).Assembly;

        foreach (var resourceName in assembly.GetManifestResourceNames()) {
            if (!resourceName.StartsWith(ResourcePrefix, StringComparison.Ordinal)) continue;

            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null) continue;

            using var reader = new StreamReader(stream, Encoding.UTF8);
            var content = reader.ReadToEnd();
            var sourcePath = "builtin:" + resourceName[ResourcePrefix.Length..];
            var parsed = SkillMarkdownParser.Parse(content, sourcePath);
            if (parsed.Skill is not null) {
                results.Add(parsed.Skill);
            } else {
                issues?.Add(new SkillLoadIssue { FilePath = sourcePath, Errors = parsed.Errors });
            }
        }

        return results;
    }
}
